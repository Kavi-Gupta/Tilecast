// Command tilecast is the single-file Windows app. It unpacks the program files appended to it into
// a temporary folder, runs the app there, saves the settings into its own file and removes the folder.
package main

import (
	"crypto/sha256"
	"encoding/hex"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"time"
	"unsafe"

	"github.com/nekohasekai/open-screen-sharing/internal/bundle"

	E "github.com/sagernet/sing/common/exceptions"
	"golang.org/x/sys/windows"
)

const (
	appName     = "Tilecast"
	appFile     = "Tilecast.exe"
	readyFile   = "launcher.ready"
	restartFile = "launcher.restart"
	updateFile  = "launcher.update"
	// Tells the app that it runs from this launcher.
	launcherVariable = "TILECAST_LAUNCHER"
	// Names the previous version for an updated launcher to delete.
	replacedVariable = "TILECAST_REPLACED"
	retryFor         = 15 * time.Second
	retryEvery       = 100 * time.Millisecond
)

func main() {
	// The mutex belongs to a thread.
	runtime.LockOSThread()
	err := run()
	if err != nil {
		text, _ := windows.UTF16PtrFromString(err.Error())
		title, _ := windows.UTF16PtrFromString(appName)
		_, _ = windows.MessageBox(0, text, title, windows.MB_ICONERROR|windows.MB_SETFOREGROUND)
		os.Exit(1)
	}
}

func run() error {
	executable, err := os.Executable()
	if err != nil {
		return err
	}
	if replaced := os.Getenv(replacedVariable); replaced != "" {
		_ = os.Unsetenv(replacedVariable)
		if strings.EqualFold(replaced, executable+".old") {
			_ = retry(func() error { return os.Remove(replaced) })
		}
	}
	sum := sha256.Sum256([]byte(strings.ToLower(executable)))
	id := appName + "-" + hex.EncodeToString(sum[:6])
	folder := filepath.Join(os.TempDir(), id)

	mutex, first, err := claim(id, folder)
	if err != nil {
		return err
	}
	if !first {
		// The running app takes over the arguments and this one ends.
		return command(folder).Start()
	}
	defer windows.CloseHandle(mutex)

	update, err := runApp(executable, folder)
	cleanErr := retry(func() error { return os.RemoveAll(folder) })
	if err != nil {
		return err
	}
	if cleanErr != nil {
		return E.Cause(cleanErr, "remove ", folder)
	}
	if update != "" {
		_ = windows.ReleaseMutex(mutex)
		next := exec.Command(executable)
		next.Env = append(os.Environ(), replacedVariable+"="+executable+".old")
		return next.Start()
	}
	return nil
}

func retry(action func() error) error {
	deadline := time.Now().Add(retryFor)
	for {
		err := action()
		if err == nil || os.IsNotExist(err) || time.Now().After(deadline) {
			return err
		}
		time.Sleep(retryEvery)
	}
}

// claim returns first when no other launcher of this file runs, and otherwise waits until the app of
// the other one is ready.
func claim(id, folder string) (mutex windows.Handle, first bool, err error) {
	name, err := windows.UTF16PtrFromString(`Local\` + id)
	if err != nil {
		return
	}
	mutex, err = windows.CreateMutex(nil, false, name)
	if mutex == 0 {
		return
	}
	deadline := time.Now().Add(time.Minute)
	for {
		result, waitErr := windows.WaitForSingleObject(mutex, uint32(retryEvery.Milliseconds()))
		switch result {
		case windows.WAIT_OBJECT_0, windows.WAIT_ABANDONED:
			return mutex, true, nil
		case windows.WAIT_FAILED:
			return mutex, false, waitErr
		}
		if _, statErr := os.Stat(filepath.Join(folder, readyFile)); statErr == nil {
			return mutex, false, nil
		}
		if time.Now().After(deadline) {
			return mutex, false, E.New("Tilecast is already running but does not respond.")
		}
	}
}

func command(folder string) *exec.Cmd {
	temporary := filepath.Join(folder, "tmp")
	app := exec.Command(filepath.Join(folder, appFile), os.Args[1:]...)
	app.Env = append(os.Environ(), launcherVariable+"=1", "TEMP="+temporary, "TMP="+temporary)
	return app
}

func runApp(executable, folder string) (update string, err error) {
	data := filepath.Join(folder, "data")
	if _, statErr := os.Stat(data); statErr == nil {
		// The last run was cut off, by a power loss for example. Its settings are the newest.
		_ = bundle.SaveState(executable, data)
	}
	err = retry(func() error { return os.RemoveAll(folder) })
	if err != nil {
		return "", err
	}
	// Restored before the program files, so that a run cut off while unpacking has nothing newer.
	staging := filepath.Join(folder, "restore")
	for _, directory := range []string{staging, filepath.Join(folder, "tmp")} {
		err = os.MkdirAll(directory, 0o700)
		if err != nil {
			return "", err
		}
	}
	err = bundle.LoadState(executable, staging)
	if err != nil {
		return "", E.Cause(err, "read the saved settings")
	}
	file, err := os.Open(executable)
	if err != nil {
		return "", err
	}
	payload, err := bundle.OpenPayload(file)
	if err == nil {
		err = bundle.Unpack(payload, folder)
	}
	_ = file.Close()
	if err != nil {
		return "", E.Cause(err, "unpack")
	}
	err = os.Rename(staging, data)
	if err != nil {
		return "", err
	}

	job, err := killWithLauncher()
	if err != nil {
		return "", err
	}
	defer windows.CloseHandle(job)
	for {
		app := command(folder)
		err = app.Start()
		if err != nil {
			return "", err
		}
		err = assign(job, app.Process.Pid)
		if err != nil {
			_ = app.Process.Kill()
			_ = app.Wait()
			return "", err
		}
		err = os.WriteFile(filepath.Join(folder, readyFile), nil, 0o600)
		if err != nil {
			return "", err
		}
		// A crash still leaves settings to save.
		_ = app.Wait()
		if os.Remove(filepath.Join(folder, restartFile)) != nil {
			break
		}
	}
	_ = os.Remove(filepath.Join(folder, readyFile))

	if source, readErr := os.ReadFile(filepath.Join(folder, updateFile)); readErr == nil {
		err = install(string(source), executable, data)
		if err == nil {
			return string(source), nil
		}
		err = E.Cause(err, "The update was not installed")
	}
	saveErr := retry(func() error { return bundle.SaveState(executable, data) })
	if saveErr != nil {
		return "", E.Cause(saveErr, "Your settings were not saved. They are kept inside ", filepath.Base(executable),
			", which needs a drive formatted as NTFS that you can write to")
	}
	return "", err
}

func killWithLauncher() (windows.Handle, error) {
	job, err := windows.CreateJobObject(nil, nil)
	if err != nil {
		return 0, err
	}
	var limits windows.JOBOBJECT_EXTENDED_LIMIT_INFORMATION
	limits.BasicLimitInformation.LimitFlags = windows.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | windows.JOB_OBJECT_LIMIT_SILENT_BREAKAWAY_OK
	_, err = windows.SetInformationJobObject(job, windows.JobObjectExtendedLimitInformation, uintptr(unsafe.Pointer(&limits)), uint32(unsafe.Sizeof(limits)))
	if err != nil {
		_ = windows.CloseHandle(job)
		return 0, err
	}
	return job, nil
}

func assign(job windows.Handle, pid int) error {
	process, err := windows.OpenProcess(windows.PROCESS_SET_QUOTA|windows.PROCESS_TERMINATE, false, uint32(pid))
	if err != nil {
		return err
	}
	defer windows.CloseHandle(process)
	return windows.AssignProcessToJobObject(job, process)
}

// install puts the downloaded version, with the current settings, in place of the running file.
// Windows lets a running file be renamed but not deleted, so the new version deletes the old one.
func install(source, executable, data string) error {
	next, previous := executable+".new", executable+".old"
	err := copyFile(source, next)
	if err == nil {
		err = bundle.SaveState(next, data)
	}
	if err == nil {
		err = os.Rename(executable, previous)
	}
	if err != nil {
		_ = os.Remove(next)
		return err
	}
	err = os.Rename(next, executable)
	if err != nil {
		_ = os.Rename(previous, executable)
		_ = os.Remove(next)
	}
	return err
}

func copyFile(source, target string) error {
	input, err := os.Open(source)
	if err != nil {
		return err
	}
	defer input.Close()
	_, err = bundle.OpenPayload(input)
	if err != nil {
		return err
	}
	output, err := os.Create(target)
	if err != nil {
		return err
	}
	_, err = io.Copy(output, input)
	closeErr := output.Close()
	if err != nil {
		return err
	}
	return closeErr
}
