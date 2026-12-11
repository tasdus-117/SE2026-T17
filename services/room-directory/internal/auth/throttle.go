package auth

import (
	"sync"
	"time"
)

type attempt struct {
	count          int
	until, expires time.Time
}
type throttle struct {
	mu            sync.Mutex
	ips, accounts map[string]attempt
	nextSweep     time.Time
}

func newThrottle() *throttle {
	return &throttle{ips: make(map[string]attempt), accounts: make(map[string]attempt)}
}
func prune(m map[string]attempt, now time.Time) {
	for k, v := range m {
		if !now.Before(v.expires) {
			delete(m, k)
		}
	}
}

func (t *throttle) allow(ip, username string, register bool, now time.Time) time.Duration {
	t.mu.Lock()
	defer t.mu.Unlock()
	if !now.Before(t.nextSweep) {
		prune(t.ips, now)
		prune(t.accounts, now)
		t.nextSweep = now.Add(time.Minute)
	}
	key := "login:" + ip
	limit := 5
	window := time.Minute
	if register {
		key = "register:" + ip
		limit = 3
		window = time.Hour
	}
	b, exists := t.ips[key]
	if exists && !now.Before(b.expires) {
		b = attempt{}
		exists = false
		delete(t.ips, key)
	}
	if !exists && len(t.ips) >= 8192 {
		return time.Minute
	}
	if b.count >= limit {
		return b.expires.Sub(now)
	}
	if b.count == 0 {
		b.expires = now.Add(window)
	}
	b.count++
	t.ips[key] = b
	if !register {
		a, exists := t.accounts[ip+":"+username]
		if !exists && len(t.accounts) >= 8192 {
			return time.Minute
		}
		if now.Before(a.until) {
			return a.until.Sub(now)
		}
	}
	return 0
}
func (t *throttle) result(ip, username string, failed bool, now time.Time) {
	t.mu.Lock()
	defer t.mu.Unlock()
	key := ip + ":" + username
	if !failed {
		delete(t.accounts, key)
		return
	}
	if _, exists := t.accounts[key]; !exists && len(t.accounts) >= 8192 {
		return
	}
	a := t.accounts[key]
	if !now.Before(a.expires) {
		a = attempt{}
	}
	a.count = min(a.count+1, 6)
	a.until = now.Add(time.Second * time.Duration(1<<uint(a.count-1)))
	a.expires = now.Add(time.Hour)
	t.accounts[key] = a
}

func (t *throttle) allowProfile(ip, user string, now time.Time) time.Duration {
	t.mu.Lock()
	defer t.mu.Unlock()
	if !now.Before(t.nextSweep) {
		prune(t.ips, now)
		prune(t.accounts, now)
		t.nextSweep = now.Add(time.Minute)
	}
	keys := []string{"profile-user:" + user, "profile-ip:" + ip}
	limits := []int{10, 30}
	for i, key := range keys {
		b, exists := t.ips[key]
		if exists && !now.Before(b.expires) {
			delete(t.ips, key)
			b, exists = attempt{}, false
		}
		if !exists && len(t.ips) >= 8190 {
			return time.Minute
		}
		if b.count >= limits[i] {
			return b.expires.Sub(now)
		}
	}
	for _, key := range keys {
		b := t.ips[key]
		if b.count == 0 {
			b.expires = now.Add(time.Minute)
		}
		b.count++
		t.ips[key] = b
	}
	return 0
}
