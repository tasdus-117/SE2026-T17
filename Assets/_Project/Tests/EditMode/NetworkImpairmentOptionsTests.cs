using System;
using System.Collections.Generic;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class NetworkImpairmentOptionsTests
    {
        [Test]
        public void DisabledSingleton_HasZeroValuesAndIsDisabled()
        {
            var options = NetworkImpairmentOptions.Disabled;
            Assert.That(options.IsEnabled, Is.False);
            Assert.That(options.OneWayLatencyMs, Is.Zero);
            Assert.That(options.OneWayLatencySeconds, Is.Zero);
            Assert.That(options.SymmetricRttMs, Is.Zero);
            Assert.That(options.JitterMs, Is.Zero);
            Assert.That(options.JitterSeconds, Is.Zero);
            Assert.That(options.LossPercent, Is.Zero);
            Assert.That(options.ScramblePercent, Is.Zero);
            Assert.That(options.ToString(), Is.EqualTo("Disabled"));
        }

        [Test]
        public void Read_WithNoFlagsOrEnvironment_ReturnsDisabledSingleton()
        {
            var result = NetworkImpairmentOptions.Read(Array.Empty<string>());
            Assert.That(result, Is.SameAs(NetworkImpairmentOptions.Disabled));
            Assert.That(result.IsEnabled, Is.False);
        }

        [Test]
        public void Read_WithExplicitZeroFlags_ReturnsDisabledSingleton()
        {
            var result = NetworkImpairmentOptions.Read(new[]
            {
                NetworkImpairmentOptions.LatencyFlag, "0",
                NetworkImpairmentOptions.JitterFlag, "0",
                NetworkImpairmentOptions.LossFlag, "0",
                NetworkImpairmentOptions.ScrambleFlag, "0"
            });
            Assert.That(result, Is.SameAs(NetworkImpairmentOptions.Disabled));
            Assert.That(result.IsEnabled, Is.False);
        }

        [Test]
        public void Read_CliFlags_ParsesOneWayLatencyJitterLossScrambleAndConvertsUnits()
        {
            var result = NetworkImpairmentOptions.Read(new[]
            {
                "--arena-client",
                NetworkImpairmentOptions.LatencyFlag, "50",
                NetworkImpairmentOptions.JitterFlag, "20",
                NetworkImpairmentOptions.LossFlag, "1.5",
                NetworkImpairmentOptions.ScrambleFlag, "2.5"
            });

            Assert.That(result.IsEnabled, Is.True);
            Assert.That(result.OneWayLatencyMs, Is.EqualTo(50d));
            Assert.That(result.OneWayLatencySeconds, Is.EqualTo(0.05d).Within(1e-9));
            Assert.That(result.SymmetricRttMs, Is.EqualTo(100d));
            Assert.That(result.JitterMs, Is.EqualTo(20d));
            Assert.That(result.JitterSeconds, Is.EqualTo(0.02d).Within(1e-9));
            Assert.That(result.LossPercent, Is.EqualTo(1.5d));
            Assert.That(result.ScramblePercent, Is.EqualTo(2.5d));
        }

        [Test]
        public void Read_EnvironmentVariables_AreHonoredAndCliOverridesEnvironment()
        {
            var env = new Dictionary<string, string>
            {
                [NetworkImpairmentOptions.LatencyEnv] = "100",
                [NetworkImpairmentOptions.JitterEnv] = "25",
                [NetworkImpairmentOptions.LossEnv] = "5",
                [NetworkImpairmentOptions.ScrambleEnv] = "4"
            };

            var fromEnv = NetworkImpairmentOptions.Read(Array.Empty<string>(), key => env.TryGetValue(key, out var v) ? v : null);
            Assert.That(fromEnv.OneWayLatencyMs, Is.EqualTo(100d));
            Assert.That(fromEnv.SymmetricRttMs, Is.EqualTo(200d));
            Assert.That(fromEnv.JitterMs, Is.EqualTo(25d));
            Assert.That(fromEnv.JitterSeconds, Is.EqualTo(0.025d).Within(1e-9));
            Assert.That(fromEnv.LossPercent, Is.EqualTo(5d));
            Assert.That(fromEnv.ScramblePercent, Is.EqualTo(4d));

            var overridden = NetworkImpairmentOptions.Read(
                new[] { NetworkImpairmentOptions.LatencyFlag, "25", NetworkImpairmentOptions.LossFlag, "1" },
                key => env.TryGetValue(key, out var v) ? v : null);
            Assert.That(overridden.OneWayLatencyMs, Is.EqualTo(25d));
            Assert.That(overridden.SymmetricRttMs, Is.EqualTo(50d));
            Assert.That(overridden.JitterMs, Is.EqualTo(25d));
            Assert.That(overridden.LossPercent, Is.EqualTo(1d));
            Assert.That(overridden.ScramblePercent, Is.EqualTo(4d));
        }

        [Test]
        public void Read_EmptyEnvironmentStrings_AreTreatedAsUnset()
        {
            var result = NetworkImpairmentOptions.Read(Array.Empty<string>(), _ => "");
            Assert.That(result, Is.SameAs(NetworkImpairmentOptions.Disabled));
        }

        [Test]
        public void Read_AcceptsExactUpperBounds()
        {
            var result = NetworkImpairmentOptions.Read(new[]
            {
                NetworkImpairmentOptions.LatencyFlag, "2000",
                NetworkImpairmentOptions.JitterFlag, "500",
                NetworkImpairmentOptions.LossFlag, "50",
                NetworkImpairmentOptions.ScrambleFlag, "50"
            });

            Assert.That(result.IsEnabled, Is.True);
            Assert.That(result.OneWayLatencyMs, Is.EqualTo(2000d));
            Assert.That(result.SymmetricRttMs, Is.EqualTo(4000d));
            Assert.That(result.JitterMs, Is.EqualTo(500d));
            Assert.That(result.JitterSeconds, Is.EqualTo(0.5d).Within(1e-9));
            Assert.That(result.LossPercent, Is.EqualTo(50d));
            Assert.That(result.ScramblePercent, Is.EqualTo(50d));
        }

        [TestCase(0d, 0d, 0d, 0d, 0d, false)]
        [TestCase(50d, 25d, 0d, 0d, 0d, true)]
        [TestCase(100d, 50d, 20d, 1d, 0d, true)]
        [TestCase(200d, 100d, 20d, 5d, 2d, true)]
        public void FromSymmetricRtt_ConvertsRttToOneWayAndJitterToSeconds(
            double rttMs, double expectedOneWayMs, double jitterMs, double lossPct, double scramblePct, bool expectedEnabled)
        {
            var options = NetworkImpairmentOptions.FromSymmetricRtt(rttMs, jitterMs, lossPct, scramblePct);
            Assert.That(options.OneWayLatencyMs, Is.EqualTo(expectedOneWayMs).Within(1e-9));
            Assert.That(options.SymmetricRttMs, Is.EqualTo(rttMs).Within(1e-9));
            Assert.That(options.JitterMs, Is.EqualTo(jitterMs).Within(1e-9));
            Assert.That(options.JitterSeconds, Is.EqualTo(jitterMs / 1000d).Within(1e-9));
            Assert.That(options.LossPercent, Is.EqualTo(lossPct).Within(1e-9));
            Assert.That(options.ScramblePercent, Is.EqualTo(scramblePct).Within(1e-9));
            Assert.That(options.IsEnabled, Is.EqualTo(expectedEnabled));
        }

        [TestCase("--arena-sim-latency-ms", "-1")]
        [TestCase("--arena-sim-latency-ms", "2000.01")]
        [TestCase("--arena-sim-latency-ms", "NaN")]
        [TestCase("--arena-sim-latency-ms", "Infinity")]
        [TestCase("--arena-sim-latency-ms", "-Infinity")]
        [TestCase("--arena-sim-latency-ms", "fast")]
        [TestCase("--arena-sim-jitter-ms", "-0.1")]
        [TestCase("--arena-sim-jitter-ms", "500.01")]
        [TestCase("--arena-sim-jitter-ms", "NaN")]
        [TestCase("--arena-sim-loss-pct", "-1")]
        [TestCase("--arena-sim-loss-pct", "50.1")]
        [TestCase("--arena-sim-loss-pct", "Infinity")]
        [TestCase("--arena-sim-scramble-pct", "-5")]
        [TestCase("--arena-sim-scramble-pct", "50.1")]
        [TestCase("--arena-sim-scramble-pct", "abc")]
        public void Read_RejectsInvalidOrOutOfRangeCliValues(string flag, string value)
        {
            Assert.Throws<ArgumentException>(() => NetworkImpairmentOptions.Read(new[] { flag, value }));
        }

        [TestCase("--arena-sim-latency-ms")]
        [TestCase("--arena-sim-jitter-ms")]
        [TestCase("--arena-sim-loss-pct")]
        [TestCase("--arena-sim-scramble-pct")]
        public void Read_RejectsMissingValueOrNextFlagAsValue(string flag)
        {
            Assert.Throws<ArgumentException>(() => NetworkImpairmentOptions.Read(new[] { flag }));
            Assert.Throws<ArgumentException>(() => NetworkImpairmentOptions.Read(new[] { flag, "--arena-port", "7777" }));
        }

        [TestCase("SMALLARENA_SIM_LATENCY_MS", "-10")]
        [TestCase("SMALLARENA_SIM_LATENCY_MS", "2500")]
        [TestCase("SMALLARENA_SIM_JITTER_MS", "600")]
        [TestCase("SMALLARENA_SIM_LOSS_PCT", "75")]
        [TestCase("SMALLARENA_SIM_SCRAMBLE_PCT", "NaN")]
        public void Read_RejectsInvalidEnvironmentValues(string envVar, string value)
        {
            Assert.Throws<ArgumentException>(() => NetworkImpairmentOptions.Read(Array.Empty<string>(), key => key == envVar ? value : null));
        }

        [Test]
        public void Read_NullArguments_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => NetworkImpairmentOptions.Read(null));
        }

        [Test]
        public void ConstructorAndFromSymmetricRtt_RejectNonFiniteAndOutOfRangeValues()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(oneWayLatencyMs: -1d));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(oneWayLatencyMs: 2001d));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(oneWayLatencyMs: double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(jitterMs: 501d));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(jitterMs: double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(lossPercent: -0.01d));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(lossPercent: 51d));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkImpairmentOptions(scramblePercent: 51d));
            Assert.Throws<ArgumentOutOfRangeException>(() => NetworkImpairmentOptions.FromSymmetricRtt(-1d));
            Assert.Throws<ArgumentOutOfRangeException>(() => NetworkImpairmentOptions.FromSymmetricRtt(4001d));
            Assert.Throws<ArgumentOutOfRangeException>(() => NetworkImpairmentOptions.FromSymmetricRtt(double.NaN));
        }
    }
}
