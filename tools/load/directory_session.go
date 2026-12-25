package main

import (
	"errors"
	"sync"
	"time"
)

// Only the serialized management worker uses this state. Empty rooms must remain
// eligible for allocation; pending becomes sticky after observing an assignment,
// until the management worker stops and the owner consumes its ticket.
type poolRoomPoller struct {
	pending map[string]bool
}

func (p *poolRoomPoller) heartbeat(d *driver, path string) (map[string]any, int) {
	v, status := d.request("heartbeat", "POST", path+"/heartbeat", d.secret,
		map[string]any{"currentPlayers": 0, "state": "WaitingForPlayers", "ownerPending": p.pending[path]}, 200)
	if status == 200 && v["allocated"] == true {
		if p.pending == nil {
			p.pending = make(map[string]bool)
		}
		p.pending[path] = true
	}
	return v, status
}

type authCredentials struct {
	accessToken, refreshToken string
	ttl                       time.Duration
}

func credentialsFromResponse(v map[string]any) (authCredentials, error) {
	access, _ := v["accessToken"].(string)
	refresh, _ := v["refreshToken"].(string)
	seconds, _ := v["expiresInSeconds"].(float64)
	// Bound duration conversion and reject absent/nonfinite TTLs without including
	// any server response or credential in the error.
	if access == "" || refresh == "" || !(seconds >= 1 && seconds <= 86400) {
		return authCredentials{}, errors.New("invalid authentication credentials or TTL")
	}
	return authCredentials{access, refresh, time.Duration(seconds * float64(time.Second))}, nil
}

func (d *driver) refreshCredentials(refreshToken string) (authCredentials, error) {
	v, status := d.request("auth-refresh", "POST", "/v1/auth/refresh", "",
		map[string]any{"refreshToken": refreshToken}, 200)
	if status != 200 {
		return authCredentials{}, errors.New("authentication refresh request failed")
	}
	return credentialsFromResponse(v)
}

type rotatingAccessToken struct {
	mu          sync.Mutex
	credentials authCredentials
	refreshAt   time.Time
	now         func() time.Time
	rotate      func(string) (authCredentials, error)
	failure     error
}

func newRotatingAccessToken(initial authCredentials, now func() time.Time, rotate func(string) (authCredentials, error)) *rotatingAccessToken {
	s := &rotatingAccessToken{credentials: initial, now: now, rotate: rotate}
	s.schedule(now())
	return s
}

func (s *rotatingAccessToken) schedule(now time.Time) {
	// Production access TTL is 900s: refresh after 600s, leaving 300s of margin.
	// Respect shorter TTLs returned by the server as well.
	s.refreshAt = now.Add(min(600*time.Second, s.credentials.ttl*2/3))
}

func (s *rotatingAccessToken) accessToken() (string, error) {
	// Keep the expiry check, HTTP rotation and credential replacement under one
	// lock: concurrent readers must never submit the same one-use refresh token.
	s.mu.Lock()
	defer s.mu.Unlock()
	if s.failure != nil {
		return "", s.failure
	}
	now := s.now()
	if !now.Before(s.refreshAt) {
		next, err := s.rotate(s.credentials.refreshToken)
		if err != nil || next.accessToken == "" || next.refreshToken == "" || next.ttl <= 0 {
			// An uncertain response may already have consumed the refresh token. Do
			// not retry it and accidentally revoke the session; fail the trial.
			s.failure = errors.New("authentication rotation failed; refresh will not be retried")
			return "", s.failure
		}
		s.credentials = next
		s.schedule(now)
	}
	return s.credentials.accessToken, nil
}
