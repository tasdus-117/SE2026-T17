package auth

import (
	"fmt"
	"os"
	"strconv"
)

type Config struct {
	DBPath                            string
	Memory, Time                      uint32
	Threads                           uint8
	MaxHashConcurrency, HashQueueSize int
}

func DefaultConfig() Config {
	return Config{DBPath: "./data/smallarena.db", Memory: 32768, Time: 2, Threads: 2, MaxHashConcurrency: 2, HashQueueSize: 16}
}

func LoadConfig() (Config, error) {
	c := DefaultConfig()
	if path := os.Getenv("AUTH_DB_PATH"); path != "" {
		c.DBPath = path
	}
	values := []struct {
		name   string
		target *int
	}{
		{"AUTH_MAX_HASH_CONCURRENCY", &c.MaxHashConcurrency}, {"AUTH_HASH_QUEUE_SIZE", &c.HashQueueSize},
	}
	for _, v := range values {
		if raw := os.Getenv(v.name); raw != "" {
			n, err := strconv.Atoi(raw)
			if err != nil {
				return c, fmt.Errorf("invalid %s", v.name)
			}
			*v.target = n
		}
	}
	for _, v := range []struct {
		name   string
		target *uint32
	}{{"AUTH_ARGON2_MEMORY_KIB", &c.Memory}, {"AUTH_ARGON2_TIME", &c.Time}} {
		if raw := os.Getenv(v.name); raw != "" {
			n, err := strconv.ParseUint(raw, 10, 32)
			if err != nil {
				return c, fmt.Errorf("invalid %s", v.name)
			}
			*v.target = uint32(n)
		}
	}
	if raw := os.Getenv("AUTH_ARGON2_THREADS"); raw != "" {
		n, err := strconv.ParseUint(raw, 10, 8)
		if err != nil {
			return c, fmt.Errorf("invalid AUTH_ARGON2_THREADS")
		}
		c.Threads = uint8(n)
	}
	return c, c.validate()
}

func (c Config) validate() error {
	if c.DBPath == "" || c.Memory < 8192 || c.Memory > 262144 || c.Time < 1 || c.Time > 10 || c.Threads < 1 || c.Threads > 16 ||
		c.MaxHashConcurrency < 1 || c.MaxHashConcurrency > 8 || c.HashQueueSize < 0 || c.HashQueueSize > 128 ||
		uint64(c.Memory)*uint64(c.MaxHashConcurrency) > 524288 {
		return fmt.Errorf("invalid auth config: hashing must fit bounded CPU/memory/queue budgets (512 MiB maximum aggregate Argon2 memory)")
	}
	return nil
}
