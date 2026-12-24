package bundle

import (
	"bytes"
	"os"
	"path/filepath"
	"testing"
)

func write(t *testing.T, path, content string) {
	t.Helper()
	if err := os.MkdirAll(filepath.Dir(path), 0o755); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(path, []byte(content), 0o644); err != nil {
		t.Fatal(err)
	}
}

func expect(t *testing.T, path, content string) {
	t.Helper()
	got, err := os.ReadFile(path)
	if err != nil || string(got) != content {
		t.Fatalf("%s: got %q, %v; want %q", path, got, err, content)
	}
}

func TestPayload(t *testing.T) {
	source, target := t.TempDir(), t.TempDir()
	write(t, filepath.Join(source, "app.exe"), "program")
	write(t, filepath.Join(source, "Assets", "icon"), "icon")
	path := filepath.Join(t.TempDir(), "bundle")
	var packed bytes.Buffer
	if err := AppendPayload(&packed, []byte("launcher"), source); err != nil {
		t.Fatal(err)
	}
	write(t, path, packed.String())
	file, err := os.Open(path)
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	payload, err := OpenPayload(file)
	if err != nil {
		t.Fatal(err)
	}
	if err = Unpack(payload, target); err != nil {
		t.Fatal(err)
	}
	expect(t, filepath.Join(target, "app.exe"), "program")
	expect(t, filepath.Join(target, "Assets", "icon"), "icon")
}

func TestTruncatedPayload(t *testing.T) {
	path := filepath.Join(t.TempDir(), "bundle")
	write(t, path, "a launcher without its program files")
	file, err := os.Open(path)
	if err != nil {
		t.Fatal(err)
	}
	defer file.Close()
	if _, err = OpenPayload(file); err == nil {
		t.Fatal("a truncated file was accepted")
	}
}

func TestStateSurvivesDamage(t *testing.T) {
	executable := filepath.Join(t.TempDir(), "Tilecast.exe")
	write(t, executable, "program")
	data := t.TempDir()
	for _, version := range []string{"one", "two", "three"} {
		write(t, filepath.Join(data, "db"), version)
		write(t, filepath.Join(data, "Caches", "big"), "cache")
		if err := SaveState(executable, data); err != nil {
			t.Fatal(err)
		}
	}
	expect(t, executable, "program")
	restored := t.TempDir()
	if err := LoadState(executable, restored); err != nil {
		t.Fatal(err)
	}
	expect(t, filepath.Join(restored, "db"), "three")
	if _, err := os.Stat(filepath.Join(restored, "Caches")); !os.IsNotExist(err) {
		t.Fatal("caches were saved")
	}
	newest, _, _ := newestSlot(executable)
	if err := os.Truncate(slots(executable)[newest], 60); err != nil {
		t.Fatal(err)
	}
	restored = t.TempDir()
	if err := LoadState(executable, restored); err != nil {
		t.Fatal(err)
	}
	expect(t, filepath.Join(restored, "db"), "two")
}
