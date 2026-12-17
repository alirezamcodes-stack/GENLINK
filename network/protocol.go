package lan

import (
	"context"
	"crypto/hmac"
	"crypto/rand"
	"crypto/sha256"
	"encoding/base32"
	"encoding/hex"
	"fmt"
	"net"
	"time"

	"github.com/coder/websocket"
	"github.com/coder/websocket/wsjson"
)

type Member struct {
	Slot                                int
	Name, MAC, Build, Session, Instance string
	Faction                             string `json:",omitempty"`
}

type Signal struct {
	Kind, Room, Proof, Token, HostKey, Error string
	User                                     Member
	Roster                                   []Member
	From, To                                 int
	SDP, Signature, Epoch                    string
	STUN, TURN                               []string
	Username, Credential                     string
	Locked                                   bool
	Relay                                    bool `json:",omitempty"`
}

func randomKey() string {
	b := make([]byte, 16)
	rand.Read(b)
	return base32.StdEncoding.WithPadding(base32.NoPadding).EncodeToString(b)
}

// 8 unambiguous symbols (32^8 = 1.1 trillion room codes, no 0/O/1/I).
const shortAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"

func randomShortKey() string {
	b := make([]byte, 8)
	rand.Read(b)
	out := make([]byte, 8)
	for i := range out {
		out[i] = shortAlphabet[b[i]&31]
	}
	return string(out)
}

func mac(key, msg string) string {
	h := hmac.New(sha256.New, []byte(key))
	h.Write([]byte(msg))
	return hex.EncodeToString(h.Sum(nil))
}
func equal(a, b string) bool { return hmac.Equal([]byte(a), []byte(b)) }
func send(ctx context.Context, c *websocket.Conn, m Signal) error {
	return sendTimeout(ctx, c, m, 15*time.Second)
}
func sendTimeout(ctx context.Context, c *websocket.Conn, m Signal, d time.Duration) error {
	timeout, cancel := context.WithTimeout(ctx, d)
	defer cancel()
	return wsjson.Write(timeout, c, m)
}
func IP(slot int) net.IP                   { return net.IPv4(10, 214, 73, byte(slot)).To4() }
func (m Member) Address() net.HardwareAddr { a, _ := net.ParseMAC(m.MAC); return a }
func signed(key string, m Signal, src, dst Member) string {
	return mac(key, fmt.Sprintf("W1|%d|%d|%s|%s|%s|%s|%s|%s", src.Slot, dst.Slot, src.Session, dst.Session, src.MAC, dst.MAC, m.Epoch, m.SDP))
}
