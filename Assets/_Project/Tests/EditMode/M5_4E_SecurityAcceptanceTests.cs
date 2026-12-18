using System;
using NUnit.Framework;
using SmallArena.Domain;

namespace SmallArena.Tests.EditMode
{
    public sealed class M5_4E_SecurityAcceptanceTests
    {
        [TestCase("http://127.0.0.1:18080")] [TestCase("http://localhost:18080")]
        [TestCase("http://[::1]:18080")] [TestCase("https://[::1]:18080")]
        [TestCase("https://api.smallarena.example.com")]
        public void AllowedOrigins_AreSharedByClientCliEnvironmentAndDedicatedOptions(string url)
        {
            Assert.That(DirectoryTransportPolicy.Validate(url), Is.EqualTo(url));
            Assert.That(DirectoryConnectionOptions.Read(new[] { "--directory-url", url }).Url, Is.EqualTo(url));
            var options = DedicatedServerOptions.Read(new[] { "--dedicated-server" }, key => key == "SMALLARENA_DIRECTORY_URL" ? url : null);
            Assert.That(options.Directory.Url, Is.EqualTo(url)); Assert.That(options.Enabled, Is.True);
        }
        [TestCase("http://203.0.113.10:18080")] [TestCase("http://api.smallarena.example.com")]
        [TestCase("http://192.168.1.10:18080")] [TestCase("http://localhost.example.com")]
        public void NonLoopbackHttp_FailsClosedWithActionableHttpsError(string url)
        {
            Assert.That(Assert.Throws<ArgumentException>(() => DirectoryTransportPolicy.Validate(url)).Message, Does.Contain("HTTPS"));
            Assert.Throws<ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--directory-url", url }));
        }
        [TestCase("https://user:pass@host")] [TestCase("https://@host")]
        [TestCase("ftp://localhost")] [TestCase("not a url")] [TestCase("https://host/path")]
        [TestCase("https://host/?secret=x")] [TestCase("https://host/#x")]
        [TestCase(" https://host")] [TestCase("https://host/./")]
        public void UnsafeUrls_AreRejectedWithoutEchoingCredentials(string url)
        {
            var error = Assert.Throws<ArgumentException>(() => DirectoryTransportPolicy.Validate(url));
            Assert.That(error.Message, Does.Not.Contain("user:pass"));
        }
        [Test]
        public void GuestRequiresExplicitTrustedServerConfiguration()
        {
            Assert.That(DedicatedServerOptions.Read(new[] { "--dedicated-server" }).Enabled, Is.True);
            Assert.Throws<System.ArgumentException>(() => DedicatedServerOptions.Read(new[] { "--dedicated-server", "--allow-guest" }));
            Assert.That(DedicatedServerOptions.Read(new[] { "--dedicated-server" }, key => key == "SMALLARENA_ALLOW_GUEST" ? "false" : null).Enabled, Is.True);
        }
    }
}
