package main

import (
	"fmt"
	"os/exec"
	"syscall"
	"unsafe"
)

var kernel = syscall.NewLazyDLL("kernel32.dll")
var psapi = syscall.NewLazyDLL("psapi.dll")

type memoryCounters struct {
	Size, Faults                                                                          uint32
	PeakWS, WS, PeakPaged, Paged, PeakNonPaged, NonPaged, Pagefile, PeakPagefile, Private uintptr
}
type ProcessSample struct {
	Seconds      float64 `json:"seconds"`
	WorkingSetMB float64 `json:"workingSetMB"`
	PrivateMB    float64 `json:"privateMB"`
	CPUSeconds   float64 `json:"cpuSeconds"`
}

func prepareProcess(cmd *exec.Cmd) {
	// CTRL_BREAK is scoped to the child's process group. Allocate a hidden console
	// only when the caller has none (CI pipe invocation); never signal the caller.
	console, _, _ := kernel.NewProc("GetConsoleWindow").Call()
	if console == 0 {
		kernel.NewProc("AllocConsole").Call()
		console, _, _ = kernel.NewProc("GetConsoleWindow").Call()
		syscall.NewLazyDLL("user32.dll").NewProc("ShowWindow").Call(console, 0)
	}
	cmd.SysProcAttr = &syscall.SysProcAttr{CreationFlags: 0x200, HideWindow: true}
}
func interruptProcess(pid int) error {
	ok, _, err := kernel.NewProc("GenerateConsoleCtrlEvent").Call(1, uintptr(pid))
	if ok == 0 {
		return fmt.Errorf("CTRL_BREAK: %w", err)
	}
	return nil
}
func sampleProcess(pid int) (ProcessSample, error) {
	h, _, err := kernel.NewProc("OpenProcess").Call(0x410, 0, uintptr(pid))
	if h == 0 {
		return ProcessSample{}, err
	}
	defer kernel.NewProc("CloseHandle").Call(h)
	m := memoryCounters{}
	m.Size = uint32(unsafe.Sizeof(m))
	ok, _, err := psapi.NewProc("GetProcessMemoryInfo").Call(h, uintptr(unsafe.Pointer(&m)), uintptr(m.Size))
	if ok == 0 {
		return ProcessSample{}, err
	}
	var created, exited, k, u syscall.Filetime
	ok, _, err = kernel.NewProc("GetProcessTimes").Call(h, uintptr(unsafe.Pointer(&created)), uintptr(unsafe.Pointer(&exited)), uintptr(unsafe.Pointer(&k)), uintptr(unsafe.Pointer(&u)))
	if ok == 0 {
		return ProcessSample{}, err
	}
	ticks := func(f syscall.Filetime) uint64 { return uint64(f.HighDateTime)<<32 | uint64(f.LowDateTime) }
	return ProcessSample{WorkingSetMB: float64(m.WS) / (1 << 20), PrivateMB: float64(m.Private) / (1 << 20), CPUSeconds: float64(ticks(k)+ticks(u)) / 1e7}, nil
}
