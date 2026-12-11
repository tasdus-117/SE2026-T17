// Package httpapi defines the HTTP control-plane trust boundary, independent of SQLite/registry locks.
package httpapi

import (
	"crypto/sha256"
	"crypto/subtle"
	"encoding/json"
	"errors"
	"net"
	"net/http"
	"net/netip"
	"strconv"
	"strings"
)

type Config struct {
	proxies  []netip.Prefix
	token    [32]byte
	hasToken bool
}

// HTTP is either loopback development or a private backend behind explicitly trusted HTTPS proxies.
func LoadConfig(address string, env func(string) string) (Config, error) {
	var c Config
	host, port, err := net.SplitHostPort(address)
	if err != nil {
		return c, errors.New("ROOM_DIRECTORY_ADDR must be an IP/localhost and port")
	}
	if _, err = strconv.ParseUint(port, 10, 16); err != nil {
		return c, errors.New("invalid ROOM_DIRECTORY_ADDR port")
	}
	local := strings.EqualFold(host, "localhost")
	if host != "" && !local {
		ip, err := netip.ParseAddr(host)
		if err != nil {
			return c, errors.New("ROOM_DIRECTORY_ADDR must use a literal IP or localhost")
		}
		local = ip.Unmap().IsLoopback()
	}
	secret := env("ROOM_DIRECTORY_AUTH_TOKEN")
	c.hasToken = secret != ""
	c.token = sha256.Sum256([]byte(secret))
	if raw := env("ROOM_DIRECTORY_TRUSTED_PROXIES"); raw != "" {
		for _, entry := range strings.Split(raw, ",") {
			entry = strings.TrimSpace(entry)
			prefix, err := netip.ParsePrefix(entry)
			if err != nil {
				ip, e := netip.ParseAddr(entry)
				if e != nil {
					return c, errors.New("invalid ROOM_DIRECTORY_TRUSTED_PROXIES IP/CIDR")
				}
				prefix = netip.PrefixFrom(ip, ip.BitLen())
			}
			if prefix.Bits() == 0 || prefix.Addr().IsUnspecified() || prefix.Addr().IsMulticast() {
				return c, errors.New("trusted proxies cannot include wildcard or unspecified networks")
			}
			c.proxies = append(c.proxies, prefix.Masked())
		}
	}
	if (!local || len(c.proxies) > 0) && (!c.hasToken || len(c.proxies) == 0) {
		return c, errors.New("non-loopback HTTP requires an HTTPS reverse proxy: configure ROOM_DIRECTORY_TRUSTED_PROXIES and ROOM_DIRECTORY_AUTH_TOKEN, or bind loopback for development")
	}
	return c, nil
}

func (c Config) Wrap(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("Cache-Control", "no-store")
		w.Header().Set("Referrer-Policy", "no-referrer")
		w.Header().Set("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'")
		fail := func(status int, code string) {
			w.Header().Set("Content-Type", "application/json")
			w.WriteHeader(status)
			_ = json.NewEncoder(w).Encode(map[string]string{"error": code})
		}
		host, _, err := net.SplitHostPort(r.RemoteAddr)
		peer, parseErr := netip.ParseAddr(host)
		trusted := false
		if err == nil && parseErr == nil {
			for _, prefix := range c.proxies {
				if prefix.Contains(peer.Unmap()) {
					trusted = true
					break
				}
			}
		}
		secure := r.TLS != nil
		if trusted {
			proto, forwarded := r.Header.Values("X-Forwarded-Proto"), r.Header.Values("X-Forwarded-For")
			if len(proto) != 1 || proto[0] != "https" || len(forwarded) != 1 {
				if r.URL.Path != "/healthz" {
					fail(403, "https_required")
					return
				}
			} else {
				ip, e := netip.ParseAddr(forwarded[0])
				if e != nil {
					fail(400, "invalid_forwarded_client")
					return
				}
				secure = true
				r.RemoteAddr = net.JoinHostPort(ip.Unmap().String(), "0")
			}
		}
		if r.URL.Path != "/healthz" && !secure && !(len(c.proxies) == 0 && err == nil && parseErr == nil && peer.Unmap().IsLoopback()) {
			fail(403, "https_required")
			return
		}
		r.Header.Del("X-Forwarded-For")
		r.Header.Del("X-Forwarded-Proto")
		r.Header.Del("Forwarded")
		if secure {
			w.Header().Set("Strict-Transport-Security", "max-age=31536000")
		}
		if strings.HasPrefix(r.URL.Path, "/v1/internal/") {
			header := r.Header.Get("Authorization")
			proof := sha256.Sum256([]byte(strings.TrimPrefix(header, "Bearer ")))
			if !c.hasToken || !strings.HasPrefix(header, "Bearer ") || subtle.ConstantTimeCompare(proof[:], c.token[:]) != 1 {
				fail(401, "unauthorized")
				return
			}
		}
		next.ServeHTTP(w, r)
	})
}
