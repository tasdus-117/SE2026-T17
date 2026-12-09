using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Client
{
    public sealed class AuthDirectoryClient : AuthSessionCoordinator, IDisposable
    {
        private readonly ClientAuthHttp transport;
        public AuthDirectoryClient(string url, ClientAuthSessionStore store) : this(new ClientAuthHttp(url), store) { }
        private AuthDirectoryClient(ClientAuthHttp http, ClientAuthSessionStore store) : base(store, http) { transport = http; }
        internal IClientAuthHttp Transport => transport;
        public void Dispose() { Store.Clear(); transport.Dispose(); }
    }

    internal sealed class ClientAuthHttp : IClientAuthHttp, IDisposable
    {
        private readonly HttpClient http;
        private readonly string url;
        public ClientAuthHttp(string url)
        {
            this.url = DirectoryConnectionOptions.Read(new[] { "--directory-url", url }).Url;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 32768 };
        }
        public T Read<T>(string json) where T : class => JsonUtility.FromJson<T>(json);
        public async Task<ClientHttpResponse> SendAsync(string method, string path, object body, IReadOnlyDictionary<string, string> headers, CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(new HttpMethod(method), url + path))
            {
                foreach (var header in headers) request.Headers.Add(header.Key, header.Value);
                if (body != null) request.Content = new StringContent(JsonUtility.ToJson(body), Encoding.UTF8, "application/json");
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellation))
                {
                    var text = await response.Content.ReadAsStringAsync();
                    if (text.Length > 32768) throw new ClientServiceException(503, "response_too_large");
                    var retry = response.Headers.RetryAfter;
                    return new ClientHttpResponse { Status = (int)response.StatusCode, Body = text,
                        RetryAfterSeconds = Math.Max(0, (int)Math.Ceiling(retry?.Delta?.TotalSeconds
                            ?? (retry?.Date - DateTimeOffset.UtcNow)?.TotalSeconds ?? 0)) };
                }
            }
        }
        public void Dispose() => http.Dispose();
    }

    public sealed class RoomDirectoryClient : AuthenticatedRoomRequests
    {
        public RoomDirectoryClient(AuthDirectoryClient auth) : base(auth, auth.Transport) { }
    }
}
