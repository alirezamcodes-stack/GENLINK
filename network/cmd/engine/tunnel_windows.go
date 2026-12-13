package main

import (
	"bufio"
	"context"
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"golang.org/x/sys/windows"
	"io"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"syscall"
	"time"
	"unsafe"
)

func publish(ctx context.Context, origin string) (string, <-chan struct{}, error) {
	exe, err := os.Executable()
	if err != nil {
		return "", nil, err
	}
	binary := filepath.Join(filepath.Dir(exe), "components", "cloudflare", "cloudflared.exe")
	f, err := os.Open(binary)
	if err != nil {
		return "", nil, err
	}
	hasher := sha256.New()
	_, err = io.Copy(hasher, f)
	f.Close()
	if err != nil || hex.EncodeToString(hasher.Sum(nil)) != "d0e5ea55d46d0d28e5b55029f5a960b08751594634eb75e43652aeeb0082bcba" {
		return "", nil, errors.New("Tunnel component failed integrity check. Reinstall GENLINK.")
	}
	// Closing the engine also closes its job, even if the UI terminates it abruptly.
	job, err := windows.CreateJobObject(nil, nil)
	if err != nil {
		return "", nil, err
	}
	limits := windows.JOBOBJECT_EXTENDED_LIMIT_INFORMATION{}
	limits.BasicLimitInformation.LimitFlags = windows.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
	if _, err = windows.SetInformationJobObject(job, windows.JobObjectExtendedLimitInformation, uintptr(unsafe.Pointer(&limits)), uint32(unsafe.Sizeof(limits))); err != nil {
		windows.CloseHandle(job)
		return "", nil, err
	}
	cmd := exec.CommandContext(ctx, binary, "tunnel", "--no-autoupdate", "--protocol", "http2", "--metrics", "127.0.0.1:0", "--url", origin)
	cmd.SysProcAttr = &syscall.SysProcAttr{HideWindow: true, CreationFlags: windows.CREATE_NO_WINDOW}
	output, err := cmd.StderrPipe()
	if err != nil {
		windows.CloseHandle(job)
		return "", nil, err
	}
	cmd.Stdout = cmd.Stderr
	if err = cmd.Start(); err != nil {
		windows.CloseHandle(job)
		return "", nil, err
	}
	process, err := windows.OpenProcess(windows.PROCESS_SET_QUOTA|windows.PROCESS_TERMINATE, false, uint32(cmd.Process.Pid))
	if err == nil {
		err = windows.AssignProcessToJobObject(job, process)
		windows.CloseHandle(process)
	}
	if err != nil {
		cmd.Process.Kill()
		cmd.Wait()
		windows.CloseHandle(job)
		return "", nil, err
	}
	address := make(chan string, 1)
	done := make(chan struct{})
	lastErr := make(chan string, 1)
	go func() {
		defer close(done)
		defer windows.CloseHandle(job)
		match := regexp.MustCompile("https://([a-z0-9-]+[.]trycloudflare[.]com)")
		scan := bufio.NewScanner(output)
		var tail string
		for scan.Scan() {
			line := scan.Text()
			if len(line) > 0 {
				tail = line
			}
			if m := match.FindStringSubmatch(line); m != nil {
				select {
				case address <- m[1]:
				default:
				}
			}
		}
		if tail != "" {
			if len(tail) > 180 {
				tail = tail[:180]
			}
			select {
			case lastErr <- tail:
			default:
			}
		}
		cmd.Wait()
	}()
	select {
	case <-done:
		detail := ""
		select {
		case detail = <-lastErr:
		default:
		}
		if detail != "" {
			return "", nil, errors.New("Cloudflare tunnel failed: " + detail)
		}
		return "", nil, errors.New("Cloudflare could not start a temporary tunnel. Check internet access and try again.")
	case <-ctx.Done():
		return "", nil, ctx.Err()
	case <-time.After(35 * time.Second):
		cmd.Process.Kill()
		return "", nil, errors.New("Cloudflare tunnel timed out")
	case name := <-address:
		return name, done, nil
	}
}
