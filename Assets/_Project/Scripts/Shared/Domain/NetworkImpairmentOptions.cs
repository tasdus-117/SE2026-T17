using System;
using System.Globalization;

namespace SmallArena.Domain
{
    /// <summary>
    /// Immutable opt-in network impairment configuration parsed from CLI flags or environment variables.
    /// Latency and jitter are explicitly one-way per send direction (matching Mirror LatencySimulation):
    /// when applied to both client-to-server and server-to-client directions, symmetric RTT is 2x OneWayLatencyMs.
    /// </summary>
    public sealed class NetworkImpairmentOptions : IEquatable<NetworkImpairmentOptions>
    {
        public const double MaxOneWayLatencyMs = 2000d;
        public const double MaxJitterMs = 500d;
        public const double MaxLossPercent = 50d;
        public const double MaxScramblePercent = 50d;

        public const string LatencyFlag = "--arena-sim-latency-ms";
        public const string JitterFlag = "--arena-sim-jitter-ms";
        public const string LossFlag = "--arena-sim-loss-pct";
        public const string ScrambleFlag = "--arena-sim-scramble-pct";

        public const string LatencyEnv = "SMALLARENA_SIM_LATENCY_MS";
        public const string JitterEnv = "SMALLARENA_SIM_JITTER_MS";
        public const string LossEnv = "SMALLARENA_SIM_LOSS_PCT";
        public const string ScrambleEnv = "SMALLARENA_SIM_SCRAMBLE_PCT";

        public static readonly NetworkImpairmentOptions Disabled = new NetworkImpairmentOptions(0d, 0d, 0d, 0d);

        public double OneWayLatencyMs { get; }
        public double JitterMs { get; }
        public double LossPercent { get; }
        public double ScramblePercent { get; }

        public bool IsEnabled => OneWayLatencyMs > 0d || JitterMs > 0d || LossPercent > 0d || ScramblePercent > 0d;
        public double OneWayLatencySeconds => OneWayLatencyMs / 1000d;
        public double SymmetricRttMs => OneWayLatencyMs * 2d;
        public double JitterSeconds => JitterMs / 1000d;

        public NetworkImpairmentOptions(
            double oneWayLatencyMs = 0d,
            double jitterMs = 0d,
            double lossPercent = 0d,
            double scramblePercent = 0d)
        {
            OneWayLatencyMs = ValidateRange(oneWayLatencyMs, MaxOneWayLatencyMs, nameof(oneWayLatencyMs));
            JitterMs = ValidateRange(jitterMs, MaxJitterMs, nameof(jitterMs));
            LossPercent = ValidateRange(lossPercent, MaxLossPercent, nameof(lossPercent));
            ScramblePercent = ValidateRange(scramblePercent, MaxScramblePercent, nameof(scramblePercent));
        }

        /// <summary>Creates a symmetric bidirectional configuration from a target round-trip time (RTT = 2 * one-way).</summary>
        public static NetworkImpairmentOptions FromSymmetricRtt(
            double rttMs,
            double jitterMs = 0d,
            double lossPercent = 0d,
            double scramblePercent = 0d)
        {
            ValidateRange(rttMs, MaxOneWayLatencyMs * 2d, nameof(rttMs));
            return new NetworkImpairmentOptions(rttMs / 2d, jitterMs, lossPercent, scramblePercent);
        }

        public static NetworkImpairmentOptions Read(string[] arguments, Func<string, string> environment = null)
        {
            if (arguments == null) throw new ArgumentNullException(nameof(arguments));

            var latencyMs = ParseOption(arguments, environment, LatencyFlag, LatencyEnv, MaxOneWayLatencyMs);
            var jitterMs = ParseOption(arguments, environment, JitterFlag, JitterEnv, MaxJitterMs);
            var lossPercent = ParseOption(arguments, environment, LossFlag, LossEnv, MaxLossPercent);
            var scramblePercent = ParseOption(arguments, environment, ScrambleFlag, ScrambleEnv, MaxScramblePercent);

            if (latencyMs == 0d && jitterMs == 0d && lossPercent == 0d && scramblePercent == 0d)
                return Disabled;

            return new NetworkImpairmentOptions(latencyMs, jitterMs, lossPercent, scramblePercent);
        }

        private static double ParseOption(
            string[] arguments,
            Func<string, string> environment,
            string flag,
            string envVariable,
            double max)
        {
            var raw = environment?.Invoke(envVariable);
            if (raw != null && raw.Length == 0) raw = null;

            for (var index = 0; index < arguments.Length; index++)
            {
                if (arguments[index] != flag) continue;
                if (++index >= arguments.Length || string.IsNullOrWhiteSpace(arguments[index])
                    || arguments[index].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new ArgumentException($"{flag} requires a finite numeric value between 0 and {max.ToString(CultureInfo.InvariantCulture)}.");
                }

                raw = arguments[index];
            }

            if (raw == null) return 0d;

            var trimmed = raw.Trim();
            if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || double.IsNaN(value) || double.IsInfinity(value) || value < 0d || value > max)
            {
                throw new ArgumentException(
                    $"{flag} / {envVariable} must be a finite number between 0 and {max.ToString(CultureInfo.InvariantCulture)} (got '{trimmed}').");
            }

            return value;
        }

        private static double ValidateRange(double value, double max, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value) || value < 0d || value > max)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    value,
                    $"{paramName} must be a finite number between 0 and {max.ToString(CultureInfo.InvariantCulture)}.");
            }

            return value;
        }

        public bool Equals(NetworkImpairmentOptions other)
        {
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;
            return OneWayLatencyMs.Equals(other.OneWayLatencyMs)
                && JitterMs.Equals(other.JitterMs)
                && LossPercent.Equals(other.LossPercent)
                && ScramblePercent.Equals(other.ScramblePercent);
        }

        public override bool Equals(object obj) => obj is NetworkImpairmentOptions other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = OneWayLatencyMs.GetHashCode();
                hash = (hash * 397) ^ JitterMs.GetHashCode();
                hash = (hash * 397) ^ LossPercent.GetHashCode();
                hash = (hash * 397) ^ ScramblePercent.GetHashCode();
                return hash;
            }
        }

        public override string ToString() => IsEnabled
            ? string.Format(
                CultureInfo.InvariantCulture,
                "OneWay={0:0.###}ms (SymmetricRTT={1:0.###}ms), Jitter={2:0.###}ms ({3:0.####}s), Loss={4:0.###}%, Scramble={5:0.###}%",
                OneWayLatencyMs, SymmetricRttMs, JitterMs, JitterSeconds, LossPercent, ScramblePercent)
            : "Disabled";
    }
}
