package lan

import (
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"crypto/sha256"
	"crypto/tls"
	"crypto/x509"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"math/big"
	"net"
	"net/http"
	"regexp"
	"strings"
	"time"

	"github.com/coder/websocket"
)

// Publisher is started only by the creator of a temporary home room.
type Publisher func(context.Context, string) (string, <-chan struct{}, error)

type homeRoute struct {
	public, pin, access, local string
}

var quickName = regexp.MustCompile("^[a-z0-9][a-z0-9-]{1,61}[a-z0-9]$")

func pinOf(der []byte) string {
	digest := sha256.Sum256(der)
	return base64.RawURLEncoding.EncodeToString(digest[:])
}
func (r homeRoute) ticket(code string) string {
	return "GL2-" + code + "@" + strings.TrimSuffix(r.public, ".trycloudflare.com") + "." + r.pin
}
func parseHome(input string) (homeRoute, string, error) {
	trimmed := ""
	switch {
	case strings.HasPrefix(input, "GL2-"):
		trimmed = strings.TrimPrefix(input, "GL2-")
	case strings.HasPrefix(input, "WF2-"):
		trimmed = strings.TrimPrefix(input, "WF2-")
	default:
		return homeRoute{}, "", errors.New("Invalid home invitation. Paste the entire code.")
	}
	code, route, ok := strings.Cut(trimmed, "@")
	name, pin, found := strings.Cut(route, ".")
	b, err := base64.RawURLEncoding.DecodeString(pin)
	if !ok || !found || !tokenRE.MatchString(code) || !quickName.MatchString(name) || err != nil || len(b) != 32 {
		return homeRoute{}, "", errors.New("Invalid home invitation. Paste the entire code.")
	}
	return homeRoute{public: name + ".trycloudflare.com", pin: pin, access: mac(code, "home-entry")}, code, nil
}
func identity() (tls.Certificate, error) {
	pub, priv, err := ed25519.GenerateKey(rand.Reader)
	if err != nil {
		return tls.Certificate{}, err
	}
	now := time.Now()
	spec := &x509.Certificate{SerialNumber: big.NewInt(1), NotBefore: now.Add(-time.Hour), NotAfter: now.Add(24 * time.Hour), DNSNames: []string{"room.invalid"}, KeyUsage: x509.KeyUsageDigitalSignature, ExtKeyUsage: []x509.ExtKeyUsage{x509.ExtKeyUsageServerAuth}}
	der, err := x509.CreateCertificate(rand.Reader, spec, spec, pub, priv)
	return tls.Certificate{Certificate: [][]byte{der}, PrivateKey: priv}, err
}
func serveLocal(ctx context.Context, h http.Handler, cert *tls.Certificate) (string, error) {
	l, err := net.Listen("tcp4", "127.0.0.1:0")
	if err != nil {
		return "", err
	}
	if cert != nil {
		l = tls.NewListener(l, &tls.Config{Certificates: []tls.Certificate{*cert}, MinVersion: tls.VersionTLS13})
	}
	server := &http.Server{Handler: h, ReadHeaderTimeout: 8 * time.Second, MaxHeaderBytes: 16384, BaseContext: func(net.Listener) context.Context { return ctx }}
	context.AfterFunc(ctx, func() { server.Close() })
	go server.Serve(l)
	return l.Addr().String(), nil
}

// The outer service only accepts a room-specific bearer and forwards bytes to
// this single in-process TLS endpoint. No user-specified destinations or files.
func entrance(access, local string) http.Handler {
	slots := make(chan struct{}, 20)
	return http.HandlerFunc(func(w http.ResponseWriter, req *http.Request) {
		if req.URL.Path != "/room" || req.Header.Get("Origin") != "" || !equal(req.Header.Get("X-Warfynx"), access) {
			http.NotFound(w, req)
			return
		}
		select {
		case slots <- struct{}{}:
			defer func() { <-slots }()
		default:
			http.Error(w, "Busy", 503)
			return
		}
		conn, err := net.DialTimeout("tcp4", local, 2*time.Second)
		if err != nil {
			http.Error(w, "Closed", 503)
			return
		}
		defer conn.Close()
		outer, err := websocket.Accept(w, req, nil)
		if err != nil {
			return
		}
		defer outer.CloseNow()
		stream := websocket.NetConn(req.Context(), outer, websocket.MessageBinary)
		outer.SetReadLimit(128 << 10)
		pctx, pcancel := context.WithCancel(req.Context())
		defer pcancel()
		go func() {
			t := time.NewTicker(25 * time.Second)
			defer t.Stop()
			for {
				select {
				case <-pctx.Done():
					return
				case <-t.C:
					wait, end := context.WithTimeout(pctx, 15*time.Second)
					err := outer.Ping(wait)
					end()
					if err != nil {
						outer.CloseNow()
						return
					}
				}
			}
		}()
		stop := context.AfterFunc(req.Context(), func() { conn.Close(); outer.CloseNow() })
		defer stop()
		go func() { io.Copy(conn, stream); conn.Close() }()
		io.Copy(stream, conn)
	})
}

var noRedirect = func(*http.Request, []*http.Request) error { return http.ErrUseLastResponse }

// Newly issued Quick Tunnel names can be negatively cached by a local resolver.
// Retry only that generated name through the provider's DNS endpoint. HTTPS
// still verifies the original hostname and the inner TLS pin is independent.
func quickHTTP(name string) *http.Client {
	t := &http.Transport{DialContext: func(ctx context.Context, network, addr string) (net.Conn, error) {
		if addr != name+":443" {
			return nil, errors.New("unexpected tunnel destination")
		}
		d := net.Dialer{Timeout: 8 * time.Second}
		conn, err := d.DialContext(ctx, network, addr)
		var dns *net.DNSError
		if !errors.As(err, &dns) {
			return conn, err
		}
		req, _ := http.NewRequestWithContext(ctx, "GET", "https://cloudflare-dns.com/dns-query?type=A&name="+name, nil)
		req.Header.Set("Accept", "application/dns-json")
		res, e := (&http.Client{CheckRedirect: noRedirect, Timeout: 6 * time.Second}).Do(req)
		if e != nil {
			return nil, err
		}
		defer res.Body.Close()
		var ans struct {
			Answer []struct {
				Type int
				Data string
			}
		}
		if json.NewDecoder(io.LimitReader(res.Body, 16384)).Decode(&ans) == nil {
			for _, a := range ans.Answer {
				ip := net.ParseIP(a.Data)
				if a.Type != 1 || ip.To4() == nil || !ip.IsGlobalUnicast() || ip.IsPrivate() {
					continue
				}
				if c, e := d.DialContext(ctx, "tcp4", net.JoinHostPort(ip.String(), "443")); e == nil {
					return c, nil
				}
			}
		}
		return nil, err
	}}
	return &http.Client{CheckRedirect: noRedirect, Transport: t}
}

func (r homeRoute) dial(lifetime, timeout context.Context, outerHTTP *http.Client) (*websocket.Conn, error) {
	// Normal public PKI on the outer connection. The inner connection uses a
	// fresh self-signed leaf pinned by SHA-256 from the private invitation.
	t := &http.Transport{TLSClientConfig: &tls.Config{MinVersion: tls.VersionTLS13, InsecureSkipVerify: true,
		VerifyConnection: func(cs tls.ConnectionState) error {
			if len(cs.PeerCertificates) != 1 || !equal(pinOf(cs.PeerCertificates[0].Raw), r.pin) {
				return errors.New("host certificate does not match invitation")
			}
			return nil
		}}}
	t.DialContext = func(ctx context.Context, network, addr string) (net.Conn, error) {
		if r.local != "" {
			return (&net.Dialer{}).DialContext(ctx, "tcp4", r.local)
		}
		h := http.Header{}
		h.Set("X-Warfynx", r.access)
		if outerHTTP == nil {
			outerHTTP = quickHTTP(r.public)
		}
		outer, _, err := websocket.Dial(timeout, "wss://"+r.public+"/room", &websocket.DialOptions{HTTPClient: outerHTTP, HTTPHeader: h})
		if err != nil {
			return nil, err
		}
		stream := websocket.NetConn(lifetime, outer, websocket.MessageBinary)
		outer.SetReadLimit(128 << 10)
		return stream, nil
	}
	client := &http.Client{Transport: t, CheckRedirect: noRedirect}
	conn, _, err := websocket.Dial(timeout, "wss://room.invalid/v1", &websocket.DialOptions{HTTPClient: client})
	return conn, err
}

func (c *Client) prepareHome(ctx context.Context, code string) (<-chan struct{}, error) {
	if c.Publish == nil {
		return nil, errors.New("Missing temporary tunnel component")
	}
	c.Report(Status{State: "Hosting", Detail: "Starting private Cloudflare tunnel"})
	c.HostKey = randomKey()
	h := &Hub{HostKey: c.HostKey, Home: true, STUN: []string{
		"stun:stun.cloudflare.com:3478",
		"stun:stun.nextcloud.com:443",
		"stun:stun.l.google.com:19302",
	}}
	cert, err := identity()
	if err != nil {
		return nil, err
	}
	local, err := serveLocal(ctx, h, &cert)
	if err != nil {
		return nil, err
	}
	access := mac(code, "home-entry")
	outer, err := serveLocal(ctx, entrance(access, local), nil)
	if err != nil {
		return nil, err
	}
	domain, closed, err := c.Publish(ctx, "http://"+outer)
	if err != nil {
		return nil, err
	}
	if !strings.HasSuffix(domain, ".trycloudflare.com") || !quickName.MatchString(strings.TrimSuffix(domain, ".trycloudflare.com")) {
		return nil, errors.New("Invalid temporary hostname")
	}
	r := homeRoute{public: domain, access: access, pin: pinOf(cert.Certificate[0])}
	c.Report(Status{State: "Hosting", Detail: "Verifying public tunnel reachability"})
	// Verify a complete pinned WebSocket handshake through the public name before
	// returning the invite. This check creates no seat and sends no room secret.
	limit, stop := context.WithTimeout(ctx, 75*time.Second)
	defer stop()
	select {
	case <-limit.Done():
		return nil, limit.Err()
	case <-closed:
		return nil, errors.New("Temporary Cloudflare tunnel closed before becoming reachable")
	case <-time.After(4 * time.Second):
	}
	for {
		attempt, end := context.WithTimeout(limit, 12*time.Second)
		conn, e := r.dial(limit, attempt, c.outerHTTP)
		end()
		if e == nil {
			conn.CloseNow()
			break
		}
		select {
		case <-limit.Done():
			return nil, fmt.Errorf("Temporary internet address unreachable: %w", e)
		case <-closed:
			return nil, errors.New("Temporary Cloudflare tunnel exited during verification")
		case <-time.After(1700 * time.Millisecond):
		}
	}
	r.local = local
	c.route = r
	return closed, nil
}
