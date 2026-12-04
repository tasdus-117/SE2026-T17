using System;
using System.Collections.Generic;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class DedicatedServerOptionsTests
    {
        [Test]
        public void OrdinaryStartup_DoesNotConsumeServiceEnvironment()
        {
            var result = DedicatedServerOptions.Read(Array.Empty<string>(), key => key == "SMALLARENA_PORT" ? "invalid" : null);
            Assert.That(result.Enabled, Is.False);
        }

        [Test]
        public void DedicatedFlag_UsesProductionDefaults()
        {
            var result = DedicatedServerOptions.Read(new[] { "--dedicated-server" });
            Assert.That(result.Enabled, Is.True);
            Assert.That(result.Port, Is.EqualTo(7777));
            Assert.That(result.MaxPlayers, Is.EqualTo(4));
            Assert.That(result.RoomName, Is.EqualTo("Small Arena"));
            Assert.That(result.RoomCode, Is.Null);
        }

        [TestCase("1")]
        [TestCase("true")]
        [TestCase("TRUE")]
        public void Environment_CanStartService_AndCliOverridesValues(string enabled)
        {
            var values = new Dictionary<string, string> { ["SMALLARENA_DEDICATED_SERVER"] = enabled,
                ["SMALLARENA_PORT"] = "7778", ["SMALLARENA_ROOM_NAME"] = "Environment", ["SMALLARENA_ROOM_CODE"] = " abc234 " };
            var result = DedicatedServerOptions.Read(new[] { "--port", "8888", "--room-name", "CLI", "--max-players", "4" },
                key => values.TryGetValue(key, out var value) ? value : null);
            Assert.That(result.Enabled, Is.True);
            Assert.That(result.Port, Is.EqualTo(8888));
            Assert.That(result.RoomName, Is.EqualTo("CLI"));
            Assert.That(result.RoomCode, Is.EqualTo("ABC234"));
        }

        [TestCase("--port", "0")]
        [TestCase("--port", "65536")]
        [TestCase("--port", "abc")]
        [TestCase("--max-players", "5")]
        [TestCase("--max-players", "2")]
        [TestCase("--room-name", " ")]
        [TestCase("--room-code", "OO1234")]
        public void InvalidConfiguration_FailsBeforeNetworkStartup(string flag, string value)
        {
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", flag, value }));
        }

        [Test]
        public void MissingValue_IsRejected()
        {
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--port" }));
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--port", "--room-name", "Test" }));
        }
    }
}
