package main

import (
	"bufio"
	"context"
	"encoding/binary"
	"encoding/json"
	"errors"
	"fmt"
	"golang.org/x/sys/windows"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"strings"
	"sync"
	"sync/atomic"
	"syscall"
	"time"
	lan "warfynx"
)

type tap struct {
	h          windows.Handle
	addr       net.HardwareAddr
	readEvent  windows.Handle
	writeEvent windows.Handle
	closeEvent windows.Handle
	readMu     sync.Mutex
	writeMu    sync.Mutex
	closed     atomic.Bool
	closeOnce  sync.Once
}

func (t *tap) MAC() net.HardwareAddr { return t.addr }

func (t *tap) Read(p []byte) (int, error) {
	t.readMu.Lock()
	defer t.readMu.Unlock()
	if t.closed.Load() {
		return 0, os.ErrClosed
	}
	return t.io(p, t.readEvent, true)
}

func (t *tap) Write(p []byte) (int, error) {
	t.writeMu.Lock()
	defer t.writeMu.Unlock()
	if t.closed.Load() {
		return 0, os.ErrClosed
	}
	return t.io(p, t.writeEvent, false)
}

// Perform overlapped ReadFile/WriteFile directly instead of wrapping the handle
// in os.File (which takes a shared readWriteLock for kindFile on Windows and
// deadlocks Write whenever Read is waiting for outgoing frames).
func (t *tap) io(p []byte, evt windows.Handle, read bool) (int, error) {
	if len(p) == 0 {
		return 0, nil
	}
	if err := windows.ResetEvent(evt); err != nil {
		return 0, err
	}
	var ov windows.Overlapped
	ov.HEvent = evt
	var n uint32
	var err error
	if read {
		err = windows.ReadFile(t.h, p, &n, &ov)
	} else {
		err = windows.WriteFile(t.h, p, &n, &ov)
	}
	if err == nil {
		runtime.KeepAlive(p)
		return int(n), nil
	}
	if err != windows.ERROR_IO_PENDING {
		runtime.KeepAlive(p)
		return 0, err
	}
	handles := []windows.Handle{evt, t.closeEvent}
	w, werr := windows.WaitForMultipleObjects(handles, false, windows.INFINITE)
	if werr != nil || w != windows.WAIT_OBJECT_0 {
		_ = windows.CancelIoEx(t.h, &ov)
		_ = windows.GetOverlappedResult(t.h, &ov, &n, true)
		runtime.KeepAlive(p)
		if werr != nil {
			return 0, werr
		}
		return 0, os.ErrClosed
	}
	err = windows.GetOverlappedResult(t.h, &ov, &n, false)
	runtime.KeepAlive(p)
	if err != nil {
		return 0, err
	}
	return int(n), nil
}

func (t *tap) Close() error {
	var closeErr error
	t.closeOnce.Do(func() {
		t.closed.Store(true)
		if t.closeEvent != 0 {
			_ = windows.SetEvent(t.closeEvent)
		}
		t.readMu.Lock()
		t.writeMu.Lock()
		if t.h != 0 && t.h != windows.InvalidHandle {
			_ = t.ioctl(6, []byte{0, 0, 0, 0})
			closeErr = windows.CloseHandle(t.h)
			t.h = windows.InvalidHandle
		}
		if t.readEvent != 0 {
			_ = windows.CloseHandle(t.readEvent)
			t.readEvent = 0
		}
		if t.writeEvent != 0 {
			_ = windows.CloseHandle(t.writeEvent)
			t.writeEvent = 0
		}
		if t.closeEvent != 0 {
			_ = windows.CloseHandle(t.closeEvent)
			t.closeEvent = 0
		}
		t.writeMu.Unlock()
		t.readMu.Unlock()
	})
	return closeErr
}

func (t *tap) ioctl(n uint32, b []byte) error {
	evt, err := windows.CreateEvent(nil, 1, 0, nil)
	if err != nil {
		return err
	}
	defer windows.CloseHandle(evt)
	ov := &windows.Overlapped{HEvent: evt}
	var count uint32
	err = windows.DeviceIoControl(t.h, 0x220000|(n<<2), &b[0], uint32(len(b)), &b[0], uint32(len(b)), &count, ov)
	if err == windows.ERROR_IO_PENDING {
		err = windows.GetOverlappedResult(t.h, ov, &count, true)
	}
	return err
}
func openTap() (*tap, error) {
	exe, err := os.Executable()
	if err != nil {
		return nil, err
	}
	data, err := os.ReadFile(filepath.Join(filepath.Dir(exe), "adapter.id"))
	if err != nil {
		return nil, errors.New("Install GENLINK using Setup to create its TAP adapter")
	}
	guid := strings.TrimSpace(strings.TrimPrefix(string(data), "\ufeff"))
	if _, err = windows.GUIDFromString(guid); err != nil {
		return nil, err
	}
	name, err := windows.UTF16PtrFromString("\\\\.\\Global\\" + guid + ".tap")
	if err != nil {
		return nil, err
	}
	h, err := windows.CreateFile(name, windows.GENERIC_READ|windows.GENERIC_WRITE, 0, nil, windows.OPEN_EXISTING, windows.FILE_ATTRIBUTE_SYSTEM|windows.FILE_FLAG_OVERLAPPED, 0)
	if err != nil {
		return nil, fmt.Errorf("open dedicated TAP: %w", err)
	}
	readEvent, err := windows.CreateEvent(nil, 1, 0, nil)
	if err != nil {
		windows.CloseHandle(h)
		return nil, err
	}
	writeEvent, err := windows.CreateEvent(nil, 1, 0, nil)
	if err != nil {
		windows.CloseHandle(readEvent)
		windows.CloseHandle(h)
		return nil, err
	}
	closeEvent, err := windows.CreateEvent(nil, 1, 0, nil)
	if err != nil {
		windows.CloseHandle(writeEvent)
		windows.CloseHandle(readEvent)
		windows.CloseHandle(h)
		return nil, err
	}
	t := &tap{h: h, addr: make(net.HardwareAddr, 6), readEvent: readEvent, writeEvent: writeEvent, closeEvent: closeEvent}
	if err = t.ioctl(1, t.addr); err != nil {
		t.Close()
		return nil, err
	}
	return t, nil
}

// Best-effort MiniLAN v0.3.2-style broadcast/multicast priority when running elevated.
// Non-admin runs rely on the persistent metric=1 and firewall rules configured by Setup.
func prioritizeBroadcastRoutes(ctx context.Context, nicName string) {
	if nicName == "" {
		return
	}
	c, cancel := context.WithTimeout(ctx, 4*time.Second)
	defer cancel()
	script := `
$n = $env:WFX_NIC
if (-not $n) { exit 0 }
Set-NetIPInterface -InterfaceAlias $n -AddressFamily IPv4 -InterfaceMetric 1 -ErrorAction SilentlyContinue
foreach ($p in '255.255.255.255/32','224.0.0.0/4') {
  Set-NetRoute -InterfaceAlias $n -DestinationPrefix $p -RouteMetric 0 -PolicyStore ActiveStore -ErrorAction SilentlyContinue
}
Set-NetConnectionProfile -InterfaceAlias $n -NetworkCategory Private -ErrorAction SilentlyContinue
`
	cmd := exec.CommandContext(c, "powershell.exe", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script)
	cmd.Env = append(os.Environ(), "WFX_NIC="+nicName)
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: windows.CREATE_NO_WINDOW}
	_ = cmd.Run()
}

func (t *tap) findAdapterAndCheckOverlap() (*net.Interface, error) {
	ifaces, err := net.Interfaces()
	if err != nil {
		return nil, err
	}
	var nic *net.Interface
	for i, n := range ifaces {
		if n.HardwareAddr.String() == t.addr.String() {
			nic = &ifaces[i]
			continue
		}
		// Ignore disconnected/down adapters with stale deprecated leases (e.g. inactive legacy adapter).
		if n.Flags&net.FlagUp == 0 {
			continue
		}
		addrs, _ := n.Addrs()
		for _, a := range addrs {
			if v, ok := a.(*net.IPNet); ok && v.Contains(lan.IP(1)) {
				return nil, fmt.Errorf("10.214.73.0/28 overlaps active adapter %s", n.Name)
			}
		}
	}
	if nic == nil {
		return nil, errors.New("GENLINK LAN adapter not found or disabled in Windows Network Connections")
	}
	return nic, nil
}

func (t *tap) Preflight(ctx context.Context) error {
	_, err := t.findAdapterAndCheckOverlap()
	return err
}

func (t *tap) Configure(ctx context.Context, slot int) error {
	nic, err := t.findAdapterAndCheckOverlap()
	if err != nil {
		return err
	}
	b := make([]byte, 16)
	copy(b, lan.IP(slot))
	copy(b[4:], net.CIDRMask(28, 32))
	copy(b[8:], lan.IP(14))
	binary.LittleEndian.PutUint32(b[12:], 3600)
	if err := t.ioctl(7, b); err != nil {
		return err
	}
	if err := t.ioctl(6, []byte{1, 0, 0, 0}); err != nil {
		return err
	}
	deadline := time.After(22 * time.Second)
	tick := time.NewTicker(250 * time.Millisecond)
	defer tick.Stop()
	for {
		select {
		case <-ctx.Done():
			return ctx.Err()
		case <-deadline:
			return errors.New("no DHCP address. Check that IPv4 is set to automatic on GENLINK LAN")
		case <-tick.C:
			a, _ := nic.Addrs()
			for _, v := range a {
				if ip, ok := v.(*net.IPNet); ok && ip.IP.Equal(lan.IP(slot)) && ip.String() == lan.IP(slot).String()+"/28" {
					probe, err := net.ListenUDP("udp4", &net.UDPAddr{IP: ip.IP})
					if err == nil {
						probe.Close()
						go prioritizeBroadcastRoutes(ctx, nic.Name)
						return nil
					}
				}
			}
		}
	}
}
func main() {
	enc := json.NewEncoder(os.Stdout)
	report := func(s lan.Status) { enc.Encode(s) }
	in := bufio.NewScanner(os.Stdin)
	var cfg lan.Settings
	if !in.Scan() || json.Unmarshal(in.Bytes(), &cfg) != nil {
		return
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	kick := make(chan int, 8)
	go func() {
		defer cancel()
		for in.Scan() {
			var k int
			if json.Unmarshal(in.Bytes(), &k) != nil || k < 2 || k > 8 {
				return
			}
			select {
			case kick <- k:
			case <-ctx.Done():
				return
			}
		}
	}()
	report(lan.Status{State: "Checking", Detail: "Opening dedicated TAP adapter"})
	t, err := openTap()
	if err == nil {
		cl := lan.Client{Settings: cfg, Adapter: t, Report: report, Kick: kick, Publish: publish}
		err = cl.Run(ctx)
	}
	if err != nil && ctx.Err() == nil {
		report(lan.Status{State: "Error", Detail: err.Error()})
	}
}
