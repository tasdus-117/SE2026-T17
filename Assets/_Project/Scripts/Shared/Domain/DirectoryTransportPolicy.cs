using System;
using System.Net;

namespace SmallArena.Domain
{
    public static class DirectoryTransportPolicy
    {
        public static string Validate(string raw)
        {
            if (raw == "") return ""; // Unconfigured Online mode remains available for local-only clients.
            if (raw == null || raw != raw.Trim() || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrEmpty(uri.Host) || !string.IsNullOrEmpty(uri.UserInfo)
                || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/")
                throw new ArgumentException("Invalid directory URL. Use an HTTP(S) origin without credentials, path, query or fragment.");
            foreach (var c in raw) if (char.IsControl(c) || char.IsWhiteSpace(c) || c == '\\')
                throw new ArgumentException("Invalid directory URL characters.");
            var authorityStart = raw.IndexOf("://", StringComparison.Ordinal) + 3;
            var pathStart = raw.IndexOf('/', authorityStart);
            var authority = pathStart < 0 ? raw.Substring(authorityStart) : raw.Substring(authorityStart, pathStart - authorityStart);
            if (authority.Contains("@") || pathStart >= 0 && raw.Substring(pathStart) != "/")
                throw new ArgumentException("Directory URL must be an origin without credentials or path.");
            var host = uri.DnsSafeHost.Trim('[', ']');
            var loopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase);
            if (IPAddress.TryParse(host, out var address))
                loopback = IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
            if (uri.Scheme == Uri.UriSchemeHttp && !loopback)
                throw new ArgumentException("HTTPS is required for non-loopback directory URLs. Configure https:// with a trusted certificate; HTTP is allowed only on localhost/loopback.");
            return raw.TrimEnd('/');
        }
    }
}
