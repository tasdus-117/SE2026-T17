package main

import (
	"math"
	"sort"
)

type Stats struct {
	Count int     `json:"count"`
	P50   float64 `json:"p50"`
	P95   float64 `json:"p95"`
	P99   float64 `json:"p99"`
	Max   float64 `json:"max"`
}

// Nearest-rank percentiles; empty samples are invalid for gates, never a pass.
func stats(values []float64) Stats {
	v := append([]float64(nil), values...)
	sort.Float64s(v)
	if len(v) == 0 {
		return Stats{}
	}
	rank := func(p float64) float64 { return v[int(math.Ceil(p*float64(len(v))))-1] }
	return Stats{len(v), rank(.5), rank(.95), rank(.99), v[len(v)-1]}
}

func within(s Stats, limit float64, maximum bool) bool {
	value := s.P95
	if maximum {
		value = s.Max
	}
	return s.Count > 0 && limit > 0 && !math.IsNaN(value) && !math.IsInf(value, 0) && value >= 0 && value <= limit
}

type AllocationRecord struct {
	Room, User string
	Generation uint64
}

// A room remains exclusive until explicitly deleted/reset. Same-owner retries
// must preserve both room and generation, and are not double allocations.
func doubleAllocations(records []AllocationRecord) int {
	rooms := map[string]AllocationRecord{}
	users := map[string]AllocationRecord{}
	failures := 0
	for _, r := range records {
		old, ok := rooms[r.Room]
		if ok && (old.User != r.User || old.Generation != r.Generation) {
			failures++
		}
		old, ok = users[r.User]
		if ok && (old.Room != r.Room || old.Generation != r.Generation) {
			failures++
		}
		rooms[r.Room] = r
		users[r.User] = r
	}
	return failures
}
