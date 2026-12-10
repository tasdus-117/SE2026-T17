package auth

import (
	"context"
	"crypto/rand"
	"crypto/subtle"
	"encoding/base64"
	"fmt"
	"regexp"
	"strings"
	"time"
	"unicode"
	"unicode/utf8"

	"golang.org/x/crypto/argon2"
)

var usernamePattern = regexp.MustCompile(`^[a-zA-Z0-9_]{3,20}$`)

// Embedded whole-password denylist; passphrases containing ordinary words remain valid.
var commonPasswords = map[string]bool{
	"password": true, "password123": true, "password123456789": true, "123456789012345": true,
	"1234567890123456": true, "qwertyuiopasdfgh": true, "letmeinletmeinletmein": true,
	"iloveyouiloveyou": true, "correct horse battery staple": true,
	"123456": true, "123456789": true, "qwerty": true, "111111": true, "123123": true,
	"abc123": true, "admin": true, "welcome": true, "letmein": true, "monkey": true,
	"dragon": true, "football": true, "iloveyou": true, "sunshine": true, "princess": true,
	"passwordpassword": true, "passwordpasswordpassword": true, "qwertyqwertyqwerty": true,
	"welcome123456789": true, "administrator123": true, "111111111111111": true,
	"000000000000000": true, "123456789123456789": true, "asdfghjklqwertyuiop": true,
}

func validPassword(password string) bool {
	n := utf8.RuneCountInString(password)
	return utf8.ValidString(password) && n >= 15 && n <= 128 && !commonPasswords[strings.ToLower(strings.TrimSpace(password))]
}
func validDisplayName(name string) bool {
	return validDisplayNameLength(name, 20)
}
func validDisplayNameLength(name string, maximum int) bool {
	n := utf8.RuneCountInString(name)
	if !utf8.ValidString(name) || n < 2 || n > maximum {
		return false
	}
	for _, r := range name {
		if !unicode.IsPrint(r) || unicode.IsControl(r) {
			return false
		}
	}
	return true
}

type passwordEngine struct {
	config         Config
	workers, queue chan struct{}
	dummy          string
}

func newPasswordEngine(c Config) (*passwordEngine, error) {
	if err := c.validate(); err != nil {
		return nil, err
	}
	p := &passwordEngine{config: c, workers: make(chan struct{}, c.MaxHashConcurrency), queue: make(chan struct{}, c.HashQueueSize)}
	var err error
	p.dummy, err = p.hash(context.Background(), "internal dummy verification passphrase")
	return p, err
}
func (p *passwordEngine) acquire(ctx context.Context) (func(), error) {
	if err := ctx.Err(); err != nil {
		return nil, err
	}
	select {
	case p.workers <- struct{}{}:
		return func() { <-p.workers }, nil
	default:
	}
	select {
	case p.queue <- struct{}{}:
	default:
		return nil, ErrOverloaded
	}
	defer func() { <-p.queue }()
	timer := time.NewTimer(3 * time.Second)
	defer timer.Stop()
	select {
	case p.workers <- struct{}{}:
		return func() { <-p.workers }, nil
	case <-ctx.Done():
		return nil, ctx.Err()
	case <-timer.C:
		return nil, ErrOverloaded
	}
}
func (p *passwordEngine) hash(ctx context.Context, password string) (string, error) {
	release, err := p.acquire(ctx)
	if err != nil {
		return "", err
	}
	defer release()
	salt := make([]byte, 16)
	if _, err = rand.Read(salt); err != nil {
		return "", err
	}
	c := p.config
	hash := argon2.IDKey([]byte(password), salt, c.Time, c.Memory, c.Threads, 32)
	return fmt.Sprintf("$argon2id$v=19$m=%d,t=%d,p=%d$%s$%s", c.Memory, c.Time, c.Threads,
		base64.RawStdEncoding.EncodeToString(salt), base64.RawStdEncoding.EncodeToString(hash)), nil
}
func (p *passwordEngine) verify(ctx context.Context, password, phc string) (bool, error) {
	parts := strings.Split(phc, "$")
	if len(parts) != 6 || parts[1] != "argon2id" || parts[2] != "v=19" {
		return false, fmt.Errorf("invalid password encoding")
	}
	var memory, iterations uint32
	var threads uint8
	if _, err := fmt.Sscanf(parts[3], "m=%d,t=%d,p=%d", &memory, &iterations, &threads); err != nil {
		return false, err
	}
	c := p.config
	if memory != c.Memory || iterations != c.Time || threads != c.Threads {
		// Stored profiles may predate config changes, but must stay inside the same resource ceiling.
		if memory < 8192 || memory > 262144 || iterations < 1 || iterations > 10 || threads < 1 || threads > 16 || uint64(memory)*uint64(c.MaxHashConcurrency) > 524288 {
			return false, fmt.Errorf("password profile exceeds budget")
		}
	}
	salt, err := base64.RawStdEncoding.DecodeString(parts[4])
	if err != nil || len(salt) != 16 {
		return false, fmt.Errorf("invalid salt")
	}
	want, err := base64.RawStdEncoding.DecodeString(parts[5])
	if err != nil || len(want) != 32 {
		return false, fmt.Errorf("invalid hash")
	}
	release, err := p.acquire(ctx)
	if err != nil {
		return false, err
	}
	defer release()
	got := argon2.IDKey([]byte(password), salt, iterations, memory, threads, 32)
	return subtle.ConstantTimeCompare(want, got) == 1, nil
}
