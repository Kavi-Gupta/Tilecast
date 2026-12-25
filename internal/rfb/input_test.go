package rfb

import (
	"crypto/aes"
	"encoding/binary"
	"net"
	"testing"
	"time"

	"github.com/nekohasekai/open-screen-sharing/internal/input"
	"github.com/nekohasekai/open-screen-sharing/internal/outbox"
)

type wirePointer struct {
	encrypted  bool
	clickCount int
	buttons    uint8
	x, y       int
}

func newInputClient(accepts ...uint8) *Client {
	client := &Client{outbox: outbox.New(), mode: ModeControl, scale: 2, inputReady: true, wrapKey: [16]byte{1, 2, 3}}
	client.info.Dialect = DialectApple
	client.info.Extended = true
	for _, message := range accepts {
		client.info.Commands[message/8] |= 0x80 >> (message % 8)
	}
	return client
}

type timedPointer struct {
	wirePointer
	elapsed time.Duration
}

func sent(t *testing.T, client *Client) []wirePointer {
	t.Helper()
	var events []wirePointer
	for _, event := range decodeSent(t, client) {
		events = append(events, event.wirePointer)
	}
	return events
}

// decodeSent writes the queue out and returns the pointer events a Mac would read from it.
func decodeSent(t *testing.T, client *Client) []timedPointer {
	t.Helper()
	local, remote := net.Pipe()
	client.outbox.Close()
	go func() {
		_ = outbox.NewWriter(local).Run(t.Context(), client.outbox)
		local.Close()
	}()
	_ = remote.SetDeadline(time.Now().Add(5 * time.Second))
	var data []byte
	buffer := make([]byte, 4096)
	for {
		n, err := remote.Read(buffer)
		data = append(data, buffer[:n]...)
		if err != nil {
			break
		}
	}
	block, err := aes.NewCipher(client.wrapKey[:])
	if err != nil {
		t.Fatal(err)
	}
	var events []timedPointer
	for len(data) > 0 {
		switch data[0] {
		case ClientMessagePointerEvent:
			events = append(events, timedPointer{wirePointer: wirePointer{
				buttons: data[1],
				x:       int(binary.BigEndian.Uint16(data[2:])), y: int(binary.BigEndian.Uint16(data[4:])),
			}})
			data = data[6:]
		case ClientMessageEncryptedEvent:
			plain := make([]byte, 16)
			block.Decrypt(plain, data[2:18])
			if plain[0] != 0 || plain[10] != 0xff {
				t.Fatalf("the Mac would drop % x", plain)
			}
			event := wirePointer{
				encrypted: true, buttons: plain[11],
				x: int(binary.BigEndian.Uint16(plain[12:])), y: int(binary.BigEndian.Uint16(plain[14:])),
			}
			if data[1]&1 != 0 {
				event.clickCount = int(data[1] >> 1)
			}
			events = append(events, timedPointer{event, time.Duration(binary.BigEndian.Uint32(plain[6:])) * time.Microsecond})
			data = data[18:]
		default:
			t.Fatalf("unexpected message 0x%02x", data[0])
		}
	}
	return events
}

func expectPointers(t *testing.T, got []wirePointer, want ...wirePointer) {
	t.Helper()
	if len(got) != len(want) {
		t.Fatalf("got %+v, want %+v", got, want)
	}
	for i := range want {
		if got[i] != want[i] {
			t.Errorf("event %d: got %+v, want %+v", i, got[i], want[i])
		}
	}
}

func TestMenuSelectionIsEncryptedThroughout(t *testing.T) {
	client := newInputClient(ClientMessageEncryptedEvent)
	for _, step := range []struct {
		x, y, clicks int
		buttons      uint8
	}{
		{100, 10, 1, 0}, // hover over File
		{100, 10, 1, input.ButtonLeft},
		{100, 10, 1, 0},
		{100, 40, 1, 0}, // move down the open menu
		{110, 60, 1, 0}, // to New
		{110, 60, 1, input.ButtonLeft},
		{110, 60, 1, 0},
	} {
		err := client.SendPointer(step.x, step.y, step.buttons, step.clicks)
		if err != nil {
			t.Fatal(err)
		}
	}
	expectPointers(t, sent(t, client),
		wirePointer{true, 0, 0, 50, 5},
		wirePointer{true, 0, 1, 50, 5},
		wirePointer{true, 0, 0, 50, 5},
		// Of queued moves only the newest is sent, and always before the next click.
		wirePointer{true, 0, 0, 55, 30},
		wirePointer{true, 0, 1, 55, 30},
		wirePointer{true, 0, 0, 55, 30})
}

func TestPointerTiming(t *testing.T) {
	client := newInputClient(ClientMessageEncryptedEvent)
	const held = 30 * time.Millisecond
	_ = client.SendPointer(10, 10, input.ButtonLeft, 1)
	time.Sleep(held)
	_ = client.SendPointer(10, 10, 0, 1)
	time.Sleep(held)
	_ = client.SendPointer(10, 10, input.ButtonLeft, 2)
	events := decodeSent(t, client)
	if len(events) != 3 {
		t.Fatalf("sent %d events, want 3", len(events))
	}
	if events[0].elapsed != 0 {
		t.Errorf("first event follows another by %v", events[0].elapsed)
	}
	for _, event := range events[1:] {
		if event.elapsed < held || event.elapsed > time.Second {
			t.Errorf("event %v after the previous one, want about %v", event.elapsed, held)
		}
	}
	if events[2].clickCount != 2 {
		t.Errorf("click count %d, want 2", events[2].clickCount)
	}
}

func TestDragKeepsTheButtonHeld(t *testing.T) {
	client := newInputClient(ClientMessageEncryptedEvent)
	_ = client.SendPointer(10, 10, input.ButtonRight, 1)
	_ = client.SendPointer(20, 20, input.ButtonRight, 1)
	_ = client.SendPointer(20, 20, 0, 1)
	expectPointers(t, sent(t, client),
		wirePointer{true, 0, 2, 5, 5}, wirePointer{true, 0, 2, 10, 10}, wirePointer{true, 0, 0, 10, 10})
}

func TestScrollPulses(t *testing.T) {
	client := newInputClient(ClientMessageEncryptedEvent)
	_ = client.SendScroll(20, 20, 0, applePointsPerPulse)
	expectPointers(t, sent(t, client), wirePointer{true, 0, wheelUp, 10, 10}, wirePointer{true, 0, 0, 10, 10})
}

func TestPlainPointerForServersWithoutEncryptedEvents(t *testing.T) {
	client := newInputClient()
	_ = client.SendPointer(20, 20, 0, 0)
	_ = client.SendPointer(20, 20, input.ButtonLeft, 1)
	expectPointers(t, sent(t, client), wirePointer{false, 0, 0, 10, 10}, wirePointer{false, 0, 1, 10, 10})
}

func TestCursorRequestsArePaced(t *testing.T) {
	client := newInputClient()
	client.mediaStream = true
	// Requests asked for within one interval become one.
	for range 20 {
		client.armCursor()
	}
	time.Sleep(cursorRequestInterval / 2)
	for range 20 {
		client.armCursor()
	}
	time.Sleep(cursorRequestInterval * 3 / 4)
	local, remote := net.Pipe()
	client.outbox.Close()
	go func() {
		_ = outbox.NewWriter(local).Run(t.Context(), client.outbox)
		local.Close()
	}()
	buffer := make([]byte, 1024)
	total := 0
	for {
		n, err := remote.Read(buffer[total:])
		total += n
		if err != nil {
			break
		}
	}
	if want := 2 * len(framebufferUpdateRequestMessage(true, 1, 1)); total != want {
		t.Fatalf("sent %d bytes of requests, want %d", total, want)
	}
}
