package main

import (
	"context"
	"encoding/json"
	"math"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"testing"
)

func TestCancelledRequestFailsAndIsCounted(t *testing.T) {
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) { w.WriteHeader(200) }))
	defer server.Close()
	ctx, cancel := context.WithCancel(context.Background())
	cancel()
	d := driver{ctx: ctx, base: server.URL, client: server.Client()}
	_, status := d.request("cancelled", "GET", "/", "", nil, 200)
	if status != 0 || d.unexpected != 1 || len(d.samples) != 1 || d.active != 0 {
		t.Fatal("cancelled request lost from error accounting")
	}
}

func TestNearestRank(t *testing.T) {
	values := make([]float64, 100)
	for i := range values {
		values[i] = float64(100 - i)
	}
	s := stats(values)
	if s.Count != 100 || s.P50 != 50 || s.P95 != 95 || s.P99 != 99 || s.Max != 100 {
		t.Fatalf("wrong nearest ranks: %+v", s)
	}
	if values[0] != 100 {
		t.Fatal("sorted caller's samples")
	}
	if stats([]float64{7}).P99 != 7 || stats(nil).Count != 0 {
		t.Fatal("singleton/empty")
	}
}
func TestDoubleAllocation(t *testing.T) {
	cases := []struct {
		name    string
		records []AllocationRecord
		fail    bool
	}{
		{"idempotent retry", []AllocationRecord{{"a", "u", 1}, {"a", "u", 1}}, false},
		{"distinct rooms", []AllocationRecord{{"a", "u", 1}, {"b", "v", 2}}, false},
		{"two owners same room", []AllocationRecord{{"a", "u", 1}, {"a", "v", 1}}, true},
		{"new generation on live room", []AllocationRecord{{"a", "u", 1}, {"a", "u", 2}}, true},
		{"same owner two rooms", []AllocationRecord{{"a", "u", 1}, {"b", "u", 2}}, true},
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			if (doubleAllocations(c.records) > 0) != c.fail {
				t.Fatal("exclusivity oracle")
			}
		})
	}
}
func healthyReport() Report {
	e := Endpoint{SuccessLatencyMS: stats([]float64{1, 2, 3})}
	return Report{SchemaVersion: 1, Kind: "directory", Endpoints: map[string]Endpoint{"list": e, "resolve": e, "resolve-flood": {RateLimited: 1}, "auth-burst": {RateLimited: 1}}, AllocateReadyMS: stats([]float64{10}), PeakInFlight: 48, CleanShutdown: true, PortReleased: true, TempDBRemoved: true, ProcessSamples: []ProcessSample{{}, {}}}
}
func TestThresholdFailures(t *testing.T) {
	cases := []struct {
		name   string
		change func(*Report)
		gate   string
	}{
		{"slow list", func(r *Report) {
			e := r.Endpoints["list"]
			e.SuccessLatencyMS = stats([]float64{501})
			r.Endpoints["list"] = e
		}, "listP95"},
		{"missing resolve", func(r *Report) { delete(r.Endpoints, "resolve") }, "resolveP95"},
		{"slow ready", func(r *Report) { r.AllocateReadyMS = stats([]float64{10001}) }, "allocateReady"},
		{"double allocation", func(r *Report) { r.DoubleAllocations = 1 }, "noDoubleAllocations"},
		{"bad status", func(r *Report) { r.UnexpectedResponses = 1 }, "expectedResponses"},
		{"5xx", func(r *Report) { r.Endpoints["failure"] = Endpoint{FiveXX: 1} }, "expectedResponses"},
		{"socket retained", func(r *Report) { r.PortReleased = false }, "cleanShutdown"},
		{"weak concurrency", func(r *Report) { r.PeakInFlight = 39 }, "concurrency"},
		{"resolve flood unlimited", func(r *Report) { delete(r.Endpoints, "resolve-flood") }, "resolveFloodLimited"},
		{"auth burst unlimited", func(r *Report) { delete(r.Endpoints, "auth-burst") }, "authBurstLimited"},
	}
	for key, v := range gates(healthyReport()) {
		if !v {
			t.Fatalf("healthy gate %s", key)
		}
	}
	for _, c := range cases {
		t.Run(c.name, func(t *testing.T) {
			r := healthyReport()
			c.change(&r)
			if gates(r)[c.gate] {
				t.Fatal("negative gate passed")
			}
		})
	}
	for _, value := range []float64{math.NaN(), math.Inf(1), -1} {
		if within(Stats{Count: 1, P95: value}, 500, false) {
			t.Fatal("invalid sample passed")
		}
	}
}
func TestStatusAccountingAndSchema(t *testing.T) {
	input := []RequestSample{{"list", 1, 200}, {"list", 2, 429}, {"list", 3, 503}, {"list", 4, 401}, {"list", 5, 0}}
	endpoints := aggregate(input, 2)
	e := endpoints["list"]
	if e.TwoXX != 1 || e.RateLimited != 1 || e.FiveXX != 1 || e.FourXX != 1 || e.TransportErrors != 1 || e.RequestsPerSecond != 2.5 || e.SuccessLatencyMS.Count != 1 || e.LatencyMS.Count != 5 {
		t.Fatalf("status buckets overlap/missing: %+v", e)
	}
	dir := t.TempDir()
	r := healthyReport()
	r.Endpoints = endpoints
	if err := writeReport(dir, r); err != nil {
		t.Fatal(err)
	}
	data, err := os.ReadFile(filepath.Join(dir, "directory.json"))
	if err != nil {
		t.Fatal(err)
	}
	var object map[string]json.RawMessage
	if err = json.Unmarshal(data, &object); err != nil {
		t.Fatal(err)
	}
	for _, field := range []string{"schemaVersion", "kind", "Commit", "Endpoints", "ProcessSamples", "AllocateReadyMS", "DoubleAllocations", "Gates", "Passed", "CleanShutdown", "MemoryGrowthMB", "CPUPercent"} {
		if _, ok := object[field]; !ok {
			t.Fatalf("missing %s", field)
		}
	}
	var roundtrip Report
	if err = json.Unmarshal(data, &roundtrip); err != nil {
		t.Fatal(err)
	}
	if roundtrip.SchemaVersion != 1 || roundtrip.Kind != "directory" || roundtrip.Endpoints["list"].RateLimited != 1 {
		t.Fatal("schema roundtrip")
	}
	if info, err := os.Stat(filepath.Join(dir, "directory.md")); err != nil || info.Size() == 0 {
		t.Fatal("markdown missing")
	}
}
