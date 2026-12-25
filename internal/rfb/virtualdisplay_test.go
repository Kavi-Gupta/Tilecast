package rfb

import (
	"encoding/binary"
	"testing"
)

func TestTwoVirtualDisplaysComeFirst(t *testing.T) {
	client := newInputClient(ClientMessageVirtualDisplay)
	if client.SetTwoVirtualDisplays(1920, 1080, 2) == nil {
		t.Error("two displays accepted on a running connection")
	}
	client.options.Prepare = func(client *Client) error { return client.SetTwoVirtualDisplays(1920, 1080, 2) }
	messages, err := client.prepare()
	if err != nil {
		t.Fatal(err)
	}
	if len(messages) != 2 || messages[0][0] != ClientMessageVirtualDisplay || messages[1][0] != ClientMessageSetDisplay {
		t.Fatalf("messages %x", messages)
	}
	if messages[1][1] != 1 {
		t.Error("the displays are not all selected")
	}
	body := messages[0][4:]
	if count := binary.BigEndian.Uint16(body[2:]); count != 2 {
		t.Fatalf("%d displays", count)
	}
	const record = 0x9c + 0x1c
	displays := body[8:]
	if len(displays) != 2*record || string(displays[:record]) != string(displays[record:]) {
		t.Fatalf("%d bytes of displays, want two equal records of %d", len(displays), record)
	}
	if flags := binary.BigEndian.Uint32(displays[0x7a:]); flags != 0 {
		t.Errorf("display flags %#x", flags)
	}
	if width := binary.BigEndian.Uint32(displays[0x9c:]); width != 3840 {
		t.Errorf("mode is %d pixels wide", width)
	}
	if err = client.SetHDR(true); err != nil {
		t.Fatal(err)
	}
	if len(client.heldDisplay) != 0 {
		t.Error("HDR asked for the two displays again")
	}
}

func TestOneVirtualDisplayFollowsTheWindow(t *testing.T) {
	message := virtualDisplayMessage(1, 1280, 800, 2, 5000, 5000, 60, false)
	if flags := binary.BigEndian.Uint32(message[4+8+0x7a:]); flags != 1 {
		t.Errorf("display flags %#x", flags)
	}
	if len(message) != 4+8+0x9c+0x1c {
		t.Errorf("%d bytes", len(message))
	}
}
