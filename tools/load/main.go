// Windows localhost load driver. This module is deliberately outside the service
// module: go test -race ./... in services/room-directory never executes load.
package main

import (
	"bytes"
	"context"
	"crypto/rand"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"os/signal"
	"path/filepath"
	"runtime"
	"sort"
	"strings"
	"sync"
	"syscall"
	"time"
)

type Endpoint struct {
	LatencyMS                                           Stats   `json:"latencyMS"`
	SuccessLatencyMS                                    Stats   `json:"successLatencyMS"`
	RequestsPerSecond                                   float64 `json:"requestsPerSecond"`
	TwoXX, FourXX, RateLimited, FiveXX, TransportErrors int
}
type RequestSample struct {
	Endpoint string
	MS       float64
	Status   int
}
type Report struct {
	ServerSHA256                               string
	ToolingSHA256                              map[string]string
	SchemaVersion                              int    `json:"schemaVersion"`
	Kind                                       string `json:"kind"`
	Commit, GoVersion, OS, Arch, StartedUTC    string
	Concurrency, PeakInFlight                  int
	DurationSeconds, RequestsPerSecond         float64
	Endpoints                                  map[string]Endpoint
	AllocateReadyMS                            Stats
	DoubleAllocations, UnexpectedResponses     int
	ProcessSamples                             []ProcessSample
	WorkingSetMB, PrivateMB, CPUPercent        Stats
	MemoryGrowthMB                             float64
	CleanShutdown, PortReleased, TempDBRemoved bool
	Gates                                      map[string]bool
	Passed                                     bool
	Error                                      string
}
type driver struct {
	ctx                      context.Context
	client                   *http.Client
	base, secret             string
	mu                       sync.Mutex
	samples                  []RequestSample
	active, peak, unexpected int
}

func (d *driver) request(label, method, path, token string, body any, expected ...int) (map[string]any, int) {
	var data []byte
	if body != nil {
		data, _ = json.Marshal(body)
	}
	req, err := http.NewRequestWithContext(d.ctx, method, d.base+path, bytes.NewReader(data))
	if err != nil {
		panic(err)
	}
	req.Header.Set("Content-Type", "application/json")
	if token != "" {
		req.Header.Set("Authorization", "Bearer "+token)
	}
	if label == "allocate" {
		req.Header.Set("Idempotency-Key", token[:12])
	}
	d.mu.Lock()
	d.active++
	if d.active > d.peak {
		d.peak = d.active
	}
	d.mu.Unlock()
	start := time.Now()
	resp, err := d.client.Do(req)
	status := 0
	result := map[string]any{}
	if err == nil {
		status = resp.StatusCode
		b, e := io.ReadAll(io.LimitReader(resp.Body, 1<<20))
		resp.Body.Close()
		if e != nil {
			status = 0
		} else if len(bytes.TrimSpace(b)) > 0 && json.Unmarshal(b, &result) != nil {
			status = 0
		}
	}
	ok := false
	for _, s := range expected {
		if s == status {
			ok = true
		}
	}
	d.mu.Lock()
	d.active--
	d.samples = append(d.samples, RequestSample{label, time.Since(start).Seconds() * 1000, status})
	if !ok {
		d.unexpected++
	}
	d.mu.Unlock()
	return result, status
}
func (d *driver) must(label, method, path, token string, body any, status int) map[string]any {
	value, got := d.request(label, method, path, token, body, status)
	if got != status {
		panic(fmt.Sprintf("%s: HTTP %d, want %d (response bodies redacted)", label, got, status))
	}
	return value
}
func parallel(n int, fn func(int)) {
	var wg sync.WaitGroup
	start := make(chan struct{})
	for i := 0; i < n; i++ {
		wg.Add(1)
		go func(i int) { defer wg.Done(); <-start; fn(i) }(i)
	}
	close(start)
	wg.Wait()
}
func secret() string {
	v := make([]byte, 32)
	if _, e := rand.Read(v); e != nil {
		panic(e)
	}
	return hex.EncodeToString(v)
}
func room(id int, players int) map[string]any {
	// Valid directory alphabet, independent of gameplay ReconnectProtocol.
	alphabet := "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"
	code := []byte("AAAAAA")
	code[4] = alphabet[(id/32)%32]
	code[5] = alphabet[id%32]
	return map[string]any{"roomId": fmt.Sprintf("%032x", id), "roomCode": string(code), "roomName": "Local load fixture", "host": "127.0.0.1", "port": 10000 + id, "currentPlayers": players, "maxPlayers": 4, "state": "WaitingForPlayers", "protocolVersion": 5}
}
func aggregate(samples []RequestSample, seconds float64) map[string]Endpoint {
	groups := map[string][]RequestSample{}
	for _, s := range samples {
		groups[s.Endpoint] = append(groups[s.Endpoint], s)
	}
	result := map[string]Endpoint{}
	for key, group := range groups {
		e := Endpoint{}
		all := []float64{}
		successful := []float64{}
		for _, s := range group {
			all = append(all, s.MS)
			switch {
			case s.Status == 0:
				e.TransportErrors++
			case s.Status >= 500:
				e.FiveXX++
			case s.Status == 429:
				e.RateLimited++
			case s.Status >= 400:
				e.FourXX++
			case s.Status >= 200 && s.Status < 300:
				e.TwoXX++
				successful = append(successful, s.MS)
			}
		}
		e.LatencyMS = stats(all)
		e.SuccessLatencyMS = stats(successful)
		e.RequestsPerSecond = float64(len(group)) / seconds
		result[key] = e
	}
	return result
}
func gates(r Report) map[string]bool {
	noErrors := r.UnexpectedResponses == 0
	for _, e := range r.Endpoints {
		noErrors = noErrors && e.FiveXX == 0 && e.TransportErrors == 0
	}
	return map[string]bool{"noDoubleAllocations": r.DoubleAllocations == 0, "listP95": within(r.Endpoints["list"].SuccessLatencyMS, 500, false), "resolveP95": within(r.Endpoints["resolve"].SuccessLatencyMS, 500, false), "allocateReady": within(r.AllocateReadyMS, 10000, true), "expectedResponses": noErrors, "concurrency": r.PeakInFlight >= 40, "cleanShutdown": r.CleanShutdown && r.PortReleased && r.TempDBRemoved, "processSampling": len(r.ProcessSamples) >= 2,
		"resolveFloodLimited": r.Endpoints["resolve-flood"].RateLimited > 0, "authBurstLimited": r.Endpoints["auth-burst"].RateLimited > 0}
}
func writeReport(path string, r Report) error {
	data, err := json.MarshalIndent(r, "", "  ")
	if err != nil {
		return err
	}
	if err = os.WriteFile(filepath.Join(path, "directory.json"), data, 0600); err != nil {
		return err
	}
	var md strings.Builder
	fmt.Fprintf(&md, "# Local room-directory load\n\nCommit `%s`; %s; %s/%s; %d workers; peak HTTP in flight %d; %.2fs; %.1f req/s; passed=%t.\n\n|Endpoint|n|p50 ms|p95 ms|p99 ms|max ms|2xx|other 4xx|429|5xx|transport|req/s|\n|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|\n", r.Commit, r.GoVersion, r.OS, r.Arch, r.Concurrency, r.PeakInFlight, r.DurationSeconds, r.RequestsPerSecond, r.Passed)
	keys := []string{}
	for k := range r.Endpoints {
		keys = append(keys, k)
	}
	sort.Strings(keys)
	for _, k := range keys {
		e := r.Endpoints[k]
		s := e.LatencyMS
		fmt.Fprintf(&md, "|%s|%d|%.3f|%.3f|%.3f|%.3f|%d|%d|%d|%d|%d|%.1f|\n", k, s.Count, s.P50, s.P95, s.P99, s.Max, e.TwoXX, e.FourXX, e.RateLimited, e.FiveXX, e.TransportErrors, e.RequestsPerSecond)
	}
	fmt.Fprintf(&md, "\nSuccess-only list p95 %.3f ms; resolve p95 %.3f ms. Allocation + serialized ACK max %.3f ms. Double allocations %d; unexpected responses %d.\n\nWorkingSet MiB p50/p95/max %.2f/%.2f/%.2f; private MiB %.2f/%.2f/%.2f; RSS growth %.2f MiB. CPU (%% of one logical core) p50/p95/max %.2f/%.2f/%.2f.\n\nClean exit=%t; port released=%t; temporary DB removed=%t. Error: %s\n\nGates: %v\n\nLocalhost HTTP only. Healthy success latency excludes intentional 429/negative traffic; all-status latency and counts are retained above. Throughput uses the entire measured workload window, including pacing and TTL wait. Default production auth hash budgets; three fresh users; no forwarded-IP spoofing. Not a VPS/WAN, soak, TLS or leak proof.\n", r.Endpoints["list"].SuccessLatencyMS.P95, r.Endpoints["resolve"].SuccessLatencyMS.P95, r.AllocateReadyMS.Max, r.DoubleAllocations, r.UnexpectedResponses, r.WorkingSetMB.P50, r.WorkingSetMB.P95, r.WorkingSetMB.Max, r.PrivateMB.P50, r.PrivateMB.P95, r.PrivateMB.Max, r.MemoryGrowthMB, r.CPUPercent.P50, r.CPUPercent.P95, r.CPUPercent.Max, r.CleanShutdown, r.PortReleased, r.TempDBRemoved, r.Error, r.Gates)
	return os.WriteFile(filepath.Join(path, "directory.md"), []byte(md.String()), 0600)
}

func run(ctx context.Context, root, out string, concurrency int, duration time.Duration) (passed bool) {
	if concurrency < 40 || concurrency > 128 || duration < 17*time.Second {
		fmt.Fprintln(os.Stderr, "require concurrency 40..128 and duration >=17s for real TTL expiry")
		return false
	}
	if err := os.MkdirAll(out, 0700); err != nil {
		fmt.Fprintln(os.Stderr, err)
		return false
	}
	r := Report{SchemaVersion: 1, Kind: "directory", GoVersion: runtime.Version(), OS: runtime.GOOS, Arch: runtime.GOARCH, StartedUTC: time.Now().UTC().Format(time.RFC3339), Concurrency: concurrency}
	sha, _ := exec.Command("git", "-C", root, "rev-parse", "HEAD").Output()
	r.Commit = strings.TrimSpace(string(sha))
	r.ToolingSHA256 = map[string]string{}
	for _, name := range []string{"go.mod", "main.go", "directory_session.go", "metrics.go", "process_windows.go", "Invoke-DirectoryLoad.ps1"} {
		data, err := os.ReadFile(filepath.Join(root, "tools", "load", name))
		if err != nil {
			fmt.Fprintln(os.Stderr, err)
			return false
		}
		sum := sha256.Sum256(data)
		r.ToolingSHA256[name] = hex.EncodeToString(sum[:])
	}
	d := &driver{ctx: ctx, client: &http.Client{Timeout: 11 * time.Second, Transport: &http.Transport{Proxy: nil, MaxIdleConnsPerHost: 256}}, secret: secret()}
	var cmd *exec.Cmd
	var wait chan error
	var log *os.File
	var temp string
	var address string
	var monitorStop chan struct{}
	var monitorDone chan struct{}
	start := time.Now()
	defer func() {
		if p := recover(); p != nil {
			r.Error = fmt.Sprint(p)
		}
		if ctx.Err() != nil {
			r.Error = "load cancelled: " + ctx.Err().Error()
		}
		if monitorStop != nil {
			close(monitorStop)
			<-monitorDone
		}
		if cmd != nil && cmd.Process != nil {
			signalErr := interruptProcess(cmd.Process.Pid)
			select {
			case e := <-wait:
				r.CleanShutdown = e == nil && signalErr == nil
			case <-time.After(5 * time.Second):
				cmd.Process.Kill()
				<-wait
				r.Error += "; forced server termination"
			}
		}
		if log != nil {
			log.Close()
		}
		d.client.CloseIdleConnections()
		if address != "" {
			l, e := net.Listen("tcp", address)
			if e == nil {
				r.PortReleased = true
				l.Close()
			}
		}
		if temp != "" {
			e := os.RemoveAll(temp)
			r.TempDBRemoved = e == nil
		}
		r.DurationSeconds = time.Since(start).Seconds()
		r.Endpoints = aggregate(d.samples, r.DurationSeconds)
		r.PeakInFlight = d.peak
		r.UnexpectedResponses = d.unexpected
		r.RequestsPerSecond = float64(len(d.samples)) / r.DurationSeconds
		ws, private, cpu := []float64{}, []float64{}, []float64{}
		for i, s := range r.ProcessSamples {
			ws = append(ws, s.WorkingSetMB)
			private = append(private, s.PrivateMB)
			if i > 0 {
				prev := r.ProcessSamples[i-1]
				cpu = append(cpu, 100*(s.CPUSeconds-prev.CPUSeconds)/(s.Seconds-prev.Seconds))
			}
		}
		r.WorkingSetMB = stats(ws)
		r.PrivateMB = stats(private)
		r.CPUPercent = stats(cpu)
		if len(ws) > 1 {
			r.MemoryGrowthMB = ws[len(ws)-1] - ws[0]
		}
		r.Gates = gates(r)
		r.Passed = r.Error == ""
		for _, v := range r.Gates {
			r.Passed = r.Passed && v
		}
		passed = r.Passed
		if e := writeReport(out, r); e != nil {
			fmt.Fprintln(os.Stderr, e)
			passed = false
		}
		if raw, e := json.Marshal(d.samples); e != nil {
			fmt.Fprintln(os.Stderr, e)
			passed = false
		} else if e = os.WriteFile(filepath.Join(out, "requests.json"), raw, 0600); e != nil {
			fmt.Fprintln(os.Stderr, e)
			passed = false
		}
		fmt.Printf("Report: %s; passed=%t; error=%s\n", out, passed, r.Error)
	}()
	var err error
	temp, err = os.MkdirTemp("", "smallarena-load-")
	if err != nil {
		panic(err)
	}
	binary := filepath.Join(out, "room-directory.exe")
	build := exec.CommandContext(ctx, "go", "build", "-o", binary, "./cmd/room-directory")
	build.Dir = filepath.Join(root, "services", "room-directory")
	if b, e := build.CombinedOutput(); e != nil {
		panic(fmt.Sprintf("build: %v %s", e, b))
	}
	if data, e := os.ReadFile(binary); e != nil {
		panic(e)
	} else {
		sum := sha256.Sum256(data)
		r.ServerSHA256 = hex.EncodeToString(sum[:])
	}
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		panic(err)
	}
	address = listener.Addr().String()
	listener.Close()
	d.base = "http://" + address
	cmd = exec.Command(binary)
	cmd.Dir = temp
	// Do not inherit auth/proxy/transport tuning or a developer's persistent DB.
	for _, v := range os.Environ() {
		key := strings.SplitN(v, "=", 2)[0]
		if !strings.HasPrefix(strings.ToUpper(key), "AUTH_") && !strings.HasPrefix(strings.ToUpper(key), "ROOM_DIRECTORY_") {
			cmd.Env = append(cmd.Env, v)
		}
	}
	cmd.Env = append(cmd.Env, "ROOM_DIRECTORY_ADDR="+address, "ROOM_DIRECTORY_AUTH_TOKEN="+d.secret, "AUTH_DB_PATH="+filepath.Join(temp, "auth.sqlite"))
	log, err = os.Create(filepath.Join(out, "server.log"))
	if err != nil {
		panic(err)
	}
	cmd.Stdout = log
	cmd.Stderr = log
	prepareProcess(cmd)
	if err = cmd.Start(); err != nil {
		panic(err)
	}
	wait = make(chan error, 1)
	go func() { wait <- cmd.Wait() }()
	ready := false
	for i := 0; i < 100; i++ {
		if ctx.Err() != nil {
			panic(ctx.Err())
		}
		resp, e := d.client.Get(d.base + "/healthz")
		if e == nil {
			resp.Body.Close()
			if resp.StatusCode == 200 {
				ready = true
				break
			}
		}
		time.Sleep(100 * time.Millisecond)
	}
	if !ready {
		panic("server readiness failed; inspect server.log")
	}
	start = time.Now()
	monitorStop = make(chan struct{})
	monitorDone = make(chan struct{})
	go func() {
		defer close(monitorDone)
		ticker := time.NewTicker(200 * time.Millisecond)
		defer ticker.Stop()
		for {
			s, e := sampleProcess(cmd.Process.Pid)
			if e == nil {
				s.Seconds = time.Since(start).Seconds()
				r.ProcessSamples = append(r.ProcessSamples, s)
			}
			select {
			case <-monitorStop:
				return
			case <-ticker.C:
			}
		}
	}()
	password := secret()
	tokens := []string{}
	var meToken *rotatingAccessToken
	for i := 0; i < 3; i++ {
		name := fmt.Sprintf("load_user_%d", i)
		body := map[string]any{"username": name, "password": password, "displayName": "Load Player"}
		d.must("auth-register", "POST", "/v1/auth/register", "", body, 201)
		v := d.must("auth-login", "POST", "/v1/auth/login", "", map[string]any{"username": name, "password": password}, 200)
		token, _ := v["accessToken"].(string)
		if token == "" {
			panic("missing access token")
		}
		tokens = append(tokens, token)
		if i == 2 {
			credentials, err := credentialsFromResponse(v)
			if err != nil {
				panic(err)
			}
			meToken = newRotatingAccessToken(credentials, time.Now, d.refreshCredentials)
		}
	}
	for _, id := range []int{1, 2, 3, 99} {
		players := 0
		if id >= 3 {
			players = 1
		}
		d.must("register", "POST", "/v1/rooms/register", d.secret, room(id, players), 200)
	}
	staleAt := time.Now()
	// A single management worker keeps empty rooms eligible, then preserves
	// ownerPending=true after assignment until the owner consumes its ticket.
	ackStop := make(chan struct{})
	ackDone := make(chan struct{})
	go func() {
		defer close(ackDone)
		ticker := time.NewTicker(20 * time.Millisecond)
		defer ticker.Stop()
		acked := map[string]bool{}
		poller := poolRoomPoller{}
		for {
			select {
			case <-ackStop:
				return
			case <-ticker.C:
				for _, id := range []int{1, 2} {
					path := fmt.Sprintf("/v1/rooms/%032x", id)
					v, status := poller.heartbeat(d, path)
					if status == 200 && v["allocated"] == true {
						verifier, _ := v["ownerKeyVerifier"].(string)
						if verifier != "" && !acked[verifier] {
							_, s := d.request("allocation-ack", "POST", path+"/allocation-ack", d.secret, map[string]any{"ownerKeyVerifier": verifier}, 200)
							if s == 200 {
								acked[verifier] = true
							}
						}
					}
				}
			}
		}
	}()
	allocations := make([]map[string]any, concurrency)
	allocationMS := make([]float64, concurrency)
	parallel(concurrency, func(i int) {
		t := time.Now()
		v, _ := d.request("allocate", "POST", "/v1/rooms/allocate", tokens[i%2], map[string]any{"protocolVersion": 5}, 200)
		allocations[i] = v
		allocationMS[i] = time.Since(t).Seconds() * 1000
	})
	close(ackStop)
	<-ackDone
	r.AllocateReadyMS = stats(allocationMS)
	records := []AllocationRecord{}
	for i, v := range allocations {
		id, _ := v["roomId"].(string)
		gen, _ := v["allocationGeneration"].(float64)
		if id == "" || gen <= 0 {
			panic("allocation missing room identity/generation")
		}
		records = append(records, AllocationRecord{id, fmt.Sprint(i % 2), uint64(gen)})
	}
	r.DoubleAllocations = doubleAllocations(records)
	consume := func(v map[string]any, ticket string, status int) {
		d.must("consume", "POST", "/v1/internal/tickets/consume", d.secret, map[string]any{"ticket": ticket, "roomId": v["roomId"], "allocationGeneration": v["allocationGeneration"], "protocolVersion": 5}, status)
	}
	for i := 0; i < 2; i++ {
		v := allocations[i]
		ticket, _ := v["admissionTicket"].(string)
		consume(v, ticket, 200)
		consume(v, ticket, 401)
		d.must("heartbeat", "POST", "/v1/rooms/"+v["roomId"].(string)+"/heartbeat", d.secret, map[string]any{"currentPlayers": 1, "state": "WaitingForPlayers", "ownerPending": false}, 200)
	}
	target := allocations[0]
	issuePath := "/v1/rooms/" + target["roomId"].(string) + "/tickets"
	issued := d.must("issue-ticket", "POST", issuePath, tokens[2], map[string]any{"protocolVersion": 5}, 201)
	ticket, _ := issued["ticket"].(string)
	consume(target, ticket, 200)
	consume(target, ticket, 401)
	parallel(concurrency, func(i int) {
		d.request("stale-ack", "POST", "/v1/rooms/"+allocations[i%2]["roomId"].(string)+"/allocation-ack", d.secret, map[string]any{"ownerKeyVerifier": secret()}, 409)
	})
	listed := d.must("list", "GET", "/v1/rooms", "", nil, 200)
	found := false
	for _, entry := range listed["rooms"].([]any) {
		if entry.(map[string]any)["roomId"] == fmt.Sprintf("%032x", 3) {
			found = true
		}
	}
	if !found {
		panic("healthy fixture absent from listing")
	}
	// Healthy resolve observations precede intentional per-IP bucket exhaustion.
	parallel(concurrency, func(i int) {
		if i < 20 {
			v, status := d.request("resolve", "GET", "/v1/rooms/code/AAAAAD", "", nil, 200)
			if status == 200 && v["roomId"] != fmt.Sprintf("%032x", 3) {
				d.mu.Lock()
				d.unexpected++
				d.mu.Unlock()
			}
		} else {
			d.request("list", "GET", "/v1/rooms", "", nil, 200)
		}
	})
	parallel(concurrency, func(i int) { d.request("resolve-flood", "GET", "/v1/rooms/code/AAAAAD", "", nil, 200, 429) })
	parallel(concurrency, func(i int) {
		d.request("auth-burst", "POST", "/v1/auth/login", "", map[string]any{"username": "load_user_0", "password": password}, 200, 429)
	})
	parallel(concurrency, func(i int) {
		d.request("auth-register-flood", "POST", "/v1/auth/register", "", map[string]any{"username": "flood_user", "password": password, "displayName": "Flood"}, 429)
	})
	parallel(concurrency, func(i int) {
		for ctx.Err() == nil && time.Since(staleAt) < duration {
			switch i % 5 {
			case 0:
				d.request("list", "GET", "/v1/rooms", "", nil, 200)
			case 1:
				d.request("register", "POST", "/v1/rooms/register", d.secret, room(100+i, 1), 200)
			case 2:
				d.request("heartbeat", "POST", fmt.Sprintf("/v1/rooms/%032x/heartbeat", 3), d.secret, map[string]any{"currentPlayers": 1, "state": "WaitingForPlayers"}, 200)
			case 3:
				d.request("stale-heartbeat", "POST", fmt.Sprintf("/v1/rooms/%032x/heartbeat", 999), d.secret, map[string]any{"currentPlayers": 0, "state": "WaitingForPlayers"}, 404)
			case 4:
				token, err := meToken.accessToken()
				if err != nil {
					d.mu.Lock()
					d.unexpected++
					d.mu.Unlock()
					return
				}
				d.request("auth-me", "GET", "/v1/auth/me", token, nil, 200)
			}
			time.Sleep(100 * time.Millisecond)
		}
	})
	d.must("expired-heartbeat", "POST", fmt.Sprintf("/v1/rooms/%032x/heartbeat", 99), d.secret, map[string]any{"currentPlayers": 1, "state": "WaitingForPlayers"}, 404)
	return true
}
func main() {
	root := flag.String("root", "../..", "repository root")
	out := flag.String("out", "", "output directory under TestResults/Load")
	n := flag.Int("concurrency", 48, "concurrent workers (40..128)")
	duration := flag.Duration("duration", 18*time.Second, "mixed phase including stale TTL (>=17s)")
	flag.Parse()
	absolute, e := filepath.Abs(*root)
	if e != nil {
		fmt.Fprintln(os.Stderr, e)
		os.Exit(1)
	}
	base := filepath.Join(absolute, "TestResults", "Load")
	if *out == "" {
		*out = filepath.Join(base, "directory-"+time.Now().UTC().Format("20060102T150405.000000000"))
	}
	dest, e := filepath.Abs(*out)
	if e != nil || !strings.HasPrefix(strings.ToLower(dest), strings.ToLower(base)+string(os.PathSeparator)) {
		fmt.Fprintln(os.Stderr, "output must be a child of repository TestResults/Load")
		os.Exit(1)
	}
	ctx, stop := signal.NotifyContext(context.Background(), os.Interrupt, syscall.SIGTERM)
	defer stop()
	if !run(ctx, absolute, dest, *n, *duration) {
		os.Exit(1)
	}
}
