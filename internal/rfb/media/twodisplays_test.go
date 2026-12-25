package media

import (
	"encoding/binary"
	"net"
	"net/netip"
	"testing"
	"time"
)

type silentSink struct{}

func (silentSink) VideoFormat(VideoFormat)         {}
func (silentSink) VideoAccessUnit(VideoAccessUnit) {}
func (silentSink) AudioFormat(AudioFormat)         {}
func (silentSink) AudioPacket(AudioPacket)         {}
func (silentSink) StreamStopped(error)             {}

func newTwoDisplayOffer(t *testing.T) *Offer {
	t.Helper()
	offer, err := NewOffer(OfferOptions{Codecs: []Codec{CodecHEVC}, VideoMode: VideoModeRemoteDesktop, DecoderMaxPixelRate: 1 << 40})
	if err != nil {
		t.Fatal(err)
	}
	offer.UpdateVideoDimensions(3840, 2160)
	return offer
}

func portsReply(video, video2 uint16) []byte {
	body := make([]byte, 26)
	binary.BigEndian.PutUint16(body, 1)
	for offset, port := range map[int]uint16{14: video, 20: video2} {
		if port != 0 {
			binary.BigEndian.PutUint16(body[offset:], port)
			binary.BigEndian.PutUint32(body[offset+2:], 1)
		}
	}
	return append(binary.BigEndian.AppendUint16(nil, uint16(len(body))), body...)
}

func TestOfferForOneDisplay(t *testing.T) {
	message := newTwoDisplayOffer(t).Message()
	if flags := binary.BigEndian.Uint32(message[6:]); flags != messageFlagNoCursor|messageFlagFrameRate60 {
		t.Errorf("flags %#x", flags)
	}
	audio, video := int(binary.BigEndian.Uint16(message[0x0a:])), int(binary.BigEndian.Uint16(message[0x0c:]))
	if second := binary.BigEndian.Uint16(message[0x0e:]); second != 0 {
		t.Errorf("second video offer of %d bytes", second)
	}
	if want := 0x80 + audio + 2*masterKeyLength + video; len(message) != want {
		t.Errorf("%d bytes, want %d", len(message), want)
	}
}

func TestTwoDisplaysOpenTwoVideoLegs(t *testing.T) {
	var servers [2]*net.UDPConn
	var ports [2]uint16
	// The stream binds the server's port numbers itself, so the server needs another address.
	for i := range servers {
		server, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4(127, 0, 0, 2)})
		if err != nil {
			t.Skip("cannot use a second loopback address: ", err)
		}
		defer server.Close()
		servers[i], ports[i] = server, uint16(server.LocalAddr().(*net.UDPAddr).Port)
	}
	offer := newTwoDisplayOffer(t)
	offer.SetTwoDisplays(true)
	stream := NewStream(StreamConfig{
		Offer: offer, Remote: netip.MustParseAddr("127.0.0.2"), Local: netip.MustParseAddr("127.0.0.1"),
		Sink: silentSink{}, Restart: func() bool { return false },
	})
	defer stream.Close()
	if err := stream.HandleRectangle(portsReply(ports[0], ports[1])); err != nil {
		t.Skip("cannot use a second loopback address: ", err)
	}

	message := offer.Message()
	want := uint32(messageFlagNoCursor | messageFlagFrameRate60 | messageFlagSecondRate60)
	if flags := binary.BigEndian.Uint32(message[6:]); flags != want {
		t.Errorf("flags %#x, want %#x", flags, want)
	}
	audio, video := int(binary.BigEndian.Uint16(message[0x0a:])), int(binary.BigEndian.Uint16(message[0x0c:]))
	video2 := int(binary.BigEndian.Uint16(message[0x0e:]))
	start := 0x80 + audio + 2*masterKeyLength + video
	if video2 == 0 || len(message) != start+2*masterKeyLength+video2 {
		t.Fatalf("%d bytes with a second offer of %d", len(message), video2)
	}
	if string(message[start:start+masterKeyLength]) != string(offer.video2Send[:]) {
		t.Error("the keys of the second display do not follow the first display's offer")
	}
	if string(message[start+2*masterKeyLength:][:8]) != "bplist00" {
		t.Error("the second offer is not a property list")
	}

	// Every leg reports to its own port with its own keys.
	for i, keys := range [][]byte{offer.videoSend[:], offer.video2Send[:]} {
		_ = servers[i].SetReadDeadline(time.Now().Add(5 * time.Second))
		packet := make([]byte, 2048)
		length, err := servers[i].Read(packet)
		if err != nil {
			t.Fatalf("display %d sent no report: %v", i, err)
		}
		if _, err = newSRTCPReceiver(keys).unprotect(packet[:length]); err != nil {
			t.Errorf("display %d: %v", i, err)
		}
	}
}

func TestSecondDisplayIgnoredUnlessAsked(t *testing.T) {
	offer := newTwoDisplayOffer(t)
	stream := NewStream(StreamConfig{
		Offer: offer, Remote: netip.MustParseAddr("127.0.0.1"), Local: netip.MustParseAddr("127.0.0.1"),
		Sink: silentSink{}, Restart: func() bool { return false },
	})
	defer stream.Close()
	if err := stream.HandleRectangle(portsReply(45871, 45872)); err != nil {
		t.Fatal(err)
	}
	if binary.BigEndian.Uint16(offer.Message()[0x0e:]) != 0 {
		t.Error("offered a second video")
	}
}
