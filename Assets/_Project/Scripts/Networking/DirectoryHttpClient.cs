using System;
using System.Collections.Generic;
using System.Text;
using SmallArena.Domain;
using UnityEngine.Networking;

namespace SmallArena.Networking
{
    public delegate Action DirectoryExchange(string method, string path, string body, Action<long, string> completed);

    /// <summary>Main-thread, polled HTTP requests. The optional exchange is a transport dependency for deterministic fixtures.</summary>
    public sealed class DirectoryHttpClient : IDisposable
    {
        private sealed class Pending { public UnityWebRequest Request; public Action Abort; public Action<long, string> Completed; public bool Active = true; }
        private readonly List<Pending> pending = new List<Pending>();
        private readonly string root, token;
        private readonly DirectoryExchange exchange;
        public bool Busy => pending.Count > 0;
        public DirectoryHttpClient(string url, string bearer = null, DirectoryExchange exchange = null)
        {
            root = DirectoryConnectionOptions.Read(new[] { "--directory-url", url }).Url;
            token = bearer; this.exchange = exchange;
        }
        public Action Send(string method, string path, string body, Action<long, string> completed, int timeout = 5)
        {
            var op = new Pending { Completed = completed }; pending.Add(op);
            if (exchange != null) op.Abort = exchange(method, path, body, (status, text) => Finish(op, status, text));
            else
            {
                op.Request = new UnityWebRequest(root + path, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = timeout,
                    redirectLimit = 0 };
                if (body != null) { op.Request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)); op.Request.SetRequestHeader("Content-Type", "application/json"); }
                if (!string.IsNullOrEmpty(token)) op.Request.SetRequestHeader("Authorization", "Bearer " + token);
                op.Request.SetRequestHeader("Cache-Control", "no-store");
                op.Request.SendWebRequest();
            }
            return () => Cancel(op);
        }
        public void Tick()
        {
            foreach (var op in pending.ToArray())
                if (op.Request != null && op.Request.isDone)
                    Finish(op, op.Request.responseCode, op.Request.downloadedBytes > 32768 ? "" : op.Request.downloadHandler.text);
        }
        private void Finish(Pending op, long status, string text)
        {
            if (!op.Active) return;
            op.Active = false; pending.Remove(op); op.Request?.Dispose();
            op.Completed(status, text ?? "");
        }
        private void Cancel(Pending op)
        {
            if (!op.Active) return;
            op.Active = false; pending.Remove(op); op.Abort?.Invoke();
            if (op.Request != null) { op.Request.Abort(); op.Request.Dispose(); }
        }
        public void Dispose() { foreach (var op in pending.ToArray()) Cancel(op); }
    }
}
