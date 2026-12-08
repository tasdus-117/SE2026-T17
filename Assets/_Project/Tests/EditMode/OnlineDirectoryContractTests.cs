using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class OnlineDirectoryContractTests
    {
        [Test]
        public void DirectoryOptions_ApplyCliOverEnvironment_AndRejectRemotePlaintext()
        {
            var result = DirectoryConnectionOptions.Read(new[] { "--directory-url", "http://127.0.0.1:8080", "--public-host", "arena.example.com", "--directory-token", "test-token" },
                key => key == "SMALLARENA_DIRECTORY_URL" ? "https://directory.example.com" : null);
            Assert.That(result.Url, Is.EqualTo("http://127.0.0.1:8080"));
            Assert.That(result.PublicHost, Is.EqualTo("arena.example.com"));
            Assert.Throws<ArgumentException>(() => DirectoryConnectionOptions.Read(new[] { "--directory-url", "http://remote.example.com" }));
        }
        [TestCase(503, "no_available_rooms", RoomJoinFailureReason.NoCapacity)]
        [TestCase(503, "service_unavailable", RoomJoinFailureReason.ServiceUnavailable)]
        [TestCase(401, "unauthorized", RoomJoinFailureReason.Unauthorized)]
        [TestCase(409, "protocol_mismatch", RoomJoinFailureReason.ProtocolMismatch)]
        [TestCase(404, "room_not_found", RoomJoinFailureReason.RoomNotFound)]
        public void OnlineFailures_AreDistinct(long status, string code, RoomJoinFailureReason expected)
        {
            Assert.That(DirectoryFailure.Map(status, code), Is.EqualTo(expected));
            Assert.That(RoomBrowserState.FailureText(expected), Is.Not.Empty);
        }
        [Test]
        public void PackagedClientUrl_IsFallbackOnly_AndUsesExistingValidation()
        {
            DirectoryConnectionOptions Read(string[] args, Func<string, string> env, string fallback)
                => DirectoryConnectionOptions.Read(args, env, fallback);
            Assert.That(Read(Array.Empty<string>(), null, "https://release.example.com/").Url, Is.EqualTo("https://release.example.com"));
            Assert.That(Read(Array.Empty<string>(), key => key == "SMALLARENA_DIRECTORY_URL" ? "https://env.example.com" : null, "https://release.example.com").Url, Is.EqualTo("https://env.example.com"));
            Assert.That(Read(new[] { "--directory-url", "http://127.0.0.1:8080" }, key => key == "SMALLARENA_DIRECTORY_URL" ? "https://env.example.com" : null, "https://release.example.com").Url, Is.EqualTo("http://127.0.0.1:8080"));
            Assert.That(Read(Array.Empty<string>(), key => key == "SMALLARENA_DIRECTORY_URL" ? "" : null, "https://release.example.com").Url, Is.Empty, "Explicit empty environment disables packaged Online.");
        }

        [TestCase("/")]
        [TestCase("////")]
        public void SlashOnlyOverride_IsRejectedBeforeFallbackSelection(string value)
        {
            Assert.Throws<ArgumentException>(() => DirectoryConnectionOptions.Read(new[] { "--directory-url", value }, defaultUrl: "https://release.example.com"));
            Assert.Throws<ArgumentException>(() => DirectoryConnectionOptions.Read(Array.Empty<string>(),
                key => key == "SMALLARENA_DIRECTORY_URL" ? value : null, "https://release.example.com"));
        }

        [Test]
        public void LocalInvalidation_PreservesOtherEndpointsAndNewEpochs_WithoutForgingWithdrawal()
        {
            var cache = new RoomDirectory(() => 0);
            var a = new RoomResolvedEndpoint("127.0.0.1", 7777, "ABC234", Guid.NewGuid().ToString("N"));
            var b = new RoomResolvedEndpoint("127.0.0.1", 7778, "DEF567", Guid.NewGuid().ToString("N"));
            cache.PublishRoom(new RoomListingInfo(a.RoomCode, "A", "Host", 1), a, 1);
            cache.PublishRoom(new RoomListingInfo(b.RoomCode, "B", "Host", 1), b, 1);
            Assert.That(cache.Invalidate(new RoomResolvedEndpoint(a.Host, 8888, a.RoomCode, a.RoomInstanceId)), Is.False);
            Assert.That(cache.Invalidate(a), Is.True);
            Assert.That(cache.ResolveRoomCode(a.RoomCode).FailureReason, Is.EqualTo(RoomJoinFailureReason.RoomNotFound));
            Assert.That(cache.ResolveRoomCode(b.RoomCode).Success, Is.True);
            Assert.That(cache.PublishRoom(new RoomListingInfo(a.RoomCode, "A", "Host", 1), a, 1), Is.False, "Duplicate stale revision cannot resurrect a failed endpoint.");
            var fresh = new RoomResolvedEndpoint(a.Host, a.Port, a.RoomCode, Guid.NewGuid().ToString("N"));
            cache.PublishRoom(new RoomListingInfo(a.RoomCode, "New", "Host", 1), fresh, 1);
            cache.Invalidate(a);
            Assert.That(cache.ResolveRoomCode(a.RoomCode).Endpoint.RoomInstanceId, Is.EqualTo(fresh.RoomInstanceId));
        }
    }
}
