// Package bundle holds the two archives of the single-file Windows app: the program files appended
// to the launcher, and the saved settings kept in alternate data streams of the same file.
package bundle

import (
	"archive/tar"
	"bytes"
	"crypto/sha256"
	"encoding/binary"
	"io"
	"io/fs"
	"os"
	"path/filepath"

	"github.com/klauspost/compress/zstd"
	E "github.com/sagernet/sing/common/exceptions"
)

const (
	payloadMagic = "TILECAST-PAYLOAD"
	stateMagic   = "TILECAST-STATE-1"
	trailerSize  = 8 + len(payloadMagic)
	headerSize   = len(stateMagic) + 8 + sha256.Size
)

// Pack writes the regular files below directory, skipping the named top-level entries.
func Pack(writer io.Writer, directory string, level zstd.EncoderLevel, skip ...string) error {
	compressor, err := zstd.NewWriter(writer, zstd.WithEncoderLevel(level))
	if err != nil {
		return err
	}
	archive := tar.NewWriter(compressor)
	err = filepath.WalkDir(directory, func(path string, entry fs.DirEntry, err error) error {
		if err != nil {
			return err
		}
		name, err := filepath.Rel(directory, path)
		if err != nil {
			return err
		}
		for _, skipped := range skip {
			if name == skipped {
				if entry.IsDir() {
					return filepath.SkipDir
				}
				return nil
			}
		}
		if !entry.Type().IsRegular() {
			return nil
		}
		content, err := os.ReadFile(path)
		if err != nil {
			return err
		}
		err = archive.WriteHeader(&tar.Header{Name: filepath.ToSlash(name), Mode: 0o644, Size: int64(len(content))})
		if err != nil {
			return err
		}
		_, err = archive.Write(content)
		return err
	})
	if err != nil {
		return err
	}
	err = archive.Close()
	if err != nil {
		return err
	}
	return compressor.Close()
}

func Unpack(reader io.Reader, directory string) error {
	decompressor, err := zstd.NewReader(reader)
	if err != nil {
		return err
	}
	defer decompressor.Close()
	archive := tar.NewReader(decompressor)
	for {
		header, err := archive.Next()
		if err == io.EOF {
			return nil
		}
		if err != nil {
			return err
		}
		name := filepath.FromSlash(header.Name)
		if !filepath.IsLocal(name) {
			return E.New("unsafe path in archive: ", header.Name)
		}
		path := filepath.Join(directory, name)
		err = os.MkdirAll(filepath.Dir(path), 0o700)
		if err != nil {
			return err
		}
		file, err := os.Create(path)
		if err != nil {
			return err
		}
		_, err = io.Copy(file, archive)
		closeErr := file.Close()
		if err != nil {
			return err
		}
		if closeErr != nil {
			return closeErr
		}
	}
}

// AppendPayload writes the launcher followed by the packed program files.
func AppendPayload(writer io.Writer, launcher []byte, directory string) error {
	var payload bytes.Buffer
	err := Pack(&payload, directory, zstd.SpeedBestCompression)
	if err != nil {
		return err
	}
	trailer := binary.LittleEndian.AppendUint64(nil, uint64(payload.Len()))
	trailer = append(trailer, payloadMagic...)
	for _, part := range [][]byte{launcher, payload.Bytes(), trailer} {
		_, err = writer.Write(part)
		if err != nil {
			return err
		}
	}
	return nil
}

func OpenPayload(file *os.File) (io.Reader, error) {
	info, err := file.Stat()
	if err != nil {
		return nil, err
	}
	trailer := make([]byte, trailerSize)
	_, err = file.ReadAt(trailer, info.Size()-int64(trailerSize))
	if err != nil {
		return nil, err
	}
	size := int64(binary.LittleEndian.Uint64(trailer))
	start := info.Size() - int64(trailerSize) - size
	if string(trailer[8:]) != payloadMagic || size <= 0 || start < 0 {
		return nil, E.New("the file is incomplete, download it again")
	}
	return io.NewSectionReader(file, start, size), nil
}

// Slots alternate, so an interrupted save leaves the previous one readable.
func slots(executable string) [2]string {
	return [2]string{executable + ":Tilecast.a", executable + ":Tilecast.b"}
}

func readSlot(path string) (generation uint64, body []byte, valid bool) {
	content, err := os.ReadFile(path)
	if err != nil || len(content) < headerSize || string(content[:len(stateMagic)]) != stateMagic {
		return 0, nil, false
	}
	sum := content[len(stateMagic)+8 : headerSize]
	signed := sha256.Sum256(append(bytes.Clone(content[len(stateMagic):len(stateMagic)+8]), content[headerSize:]...))
	if !bytes.Equal(sum, signed[:]) {
		return 0, nil, false
	}
	return binary.LittleEndian.Uint64(content[len(stateMagic):]), content[headerSize:], true
}

func newestSlot(executable string) (index int, generation uint64, body []byte) {
	index = -1
	for candidate, path := range slots(executable) {
		found, content, valid := readSlot(path)
		if valid && (index < 0 || found > generation) {
			index, generation, body = candidate, found, content
		}
	}
	return
}

// LoadState restores the settings saved in executable, if there are any.
func LoadState(executable, directory string) error {
	index, _, body := newestSlot(executable)
	if index < 0 {
		return nil
	}
	return Unpack(bytes.NewReader(body), directory)
}

// SaveState stores directory without its caches in executable.
func SaveState(executable, directory string) error {
	var body bytes.Buffer
	err := Pack(&body, directory, zstd.SpeedDefault, "Caches")
	if err != nil {
		return err
	}
	index, generation, _ := newestSlot(executable)
	counter := binary.LittleEndian.AppendUint64(nil, generation+1)
	sum := sha256.Sum256(append(bytes.Clone(counter), body.Bytes()...))
	content := append([]byte(stateMagic), counter...)
	content = append(content, sum[:]...)
	content = append(content, body.Bytes()...)
	path := slots(executable)[(index+1)%2]
	err = os.WriteFile(path, content, 0o600)
	if err != nil {
		return err
	}
	written, _, valid := readSlot(path)
	if !valid || written != generation+1 {
		return E.New("the saved settings could not be read back")
	}
	return nil
}
