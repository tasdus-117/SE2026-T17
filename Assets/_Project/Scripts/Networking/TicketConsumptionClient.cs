using System;
using SmallArena.Domain;
using UnityEngine;

namespace SmallArena.Networking
{
    public interface ITicketConsumptionClient : IDisposable
    {
        Action Consume(string ticket, string roomId, ulong generation, string attemptId, Action<VerifiedPlayerIdentity?> completed);
        void Tick();
    }

    public sealed class HttpTicketConsumptionClient : ITicketConsumptionClient
    {
        private readonly DirectoryHttpClient http;
        public HttpTicketConsumptionClient(DirectoryConnectionOptions options, DirectoryExchange exchange = null)
        {
            if (string.IsNullOrEmpty(options?.Url) || string.IsNullOrEmpty(options.Token))
                throw new ArgumentException("Ticket verification requires a directory URL and management token.");
            http = new DirectoryHttpClient(options.Url, options.Token, exchange);
        }
        public Action Consume(string ticket, string roomId, ulong generation, string attemptId, Action<VerifiedPlayerIdentity?> completed)
        {
            return http.Send("POST", "/v1/internal/tickets/consume", JsonUtility.ToJson(new TicketConsumptionRequest
                { ticket = ticket, roomId = roomId, allocationGeneration = generation, admissionAttemptId = attemptId }), (status, body) =>
            {
                VerifiedPlayerIdentity? identity = null;
                if (status == 200)
                    try { identity = JsonUtility.FromJson<TicketConsumptionResponse>(body)?.Verified(); }
                    catch (ArgumentException) { }
                completed(identity);
            });
        }
        public void Tick() => http.Tick();
        public void Dispose() => http.Dispose();
    }
}
