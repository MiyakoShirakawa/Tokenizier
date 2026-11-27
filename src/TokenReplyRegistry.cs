using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Bridge.IstaManualAuth
{
    internal static class OwnedFiles
    {
        internal static void CheckPath(string root, string path)
        {
            root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            path = Path.GetFullPath(path);
            if (!String.Equals(root, path, StringComparison.OrdinalIgnoreCase) &&
                !path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Owned path escaped its directory.");
            string cursor = root;
            for (string ancestor = root; ancestor != null; ancestor = Path.GetDirectoryName(ancestor)) CheckReparse(ancestor);
            if (path.Length > root.Length) foreach (string part in path.Substring(root.Length + 1).Split(Path.DirectorySeparatorChar)) {
                cursor = Path.Combine(cursor, part); CheckReparse(cursor);
            }
        }

        private static void CheckReparse(string path)
        {
            if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse points are not accepted in owned paths.");
        }

        internal static string EnsureDirectory(string root, string path)
        {
            CheckPath(root, path); Directory.CreateDirectory(path); CheckPath(root, path); return path;
        }
    }

    internal sealed class TokenReplyRegistry : IDisposable
    {
        private sealed class Pending
        {
            internal AuthRequest Request;
            internal string SavedDirectory;
            internal bool Ready;
            internal bool Exported;
            internal bool Finished;
            internal bool InFlight;
            internal bool NativeResultPending;
            internal object NativeResultScope;
            internal CancellationToken Cancellation;
            internal CancellationTokenRegistration CancellationRegistration;
        }

        private sealed class Lease
        {
            internal string Directory;
            internal string Path;
            internal FileStream Lock;
            internal FileStream ReadLock;
            internal Pending Pending;
            internal bool CreatedLock;
            internal bool CreatedMarker;
            internal bool CreatedResponse;
            internal bool Parsing;
        }

        private readonly object gate = new object();
        private readonly ConditionalWeakTable<object, Pending> pending = new ConditionalWeakTable<object, Pending>();
        private readonly Dictionary<string, Lease> leases = new Dictionary<string, Lease>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<Pending> nativeResults = new HashSet<Pending>();
        private readonly CaptureStore store;
        private readonly string root;
        private bool disposed;
        internal int CleanupFailures { get; private set; }

        internal TokenReplyRegistry(CaptureStore store, string workRoot)
        {
            this.store = store; root = Path.GetFullPath(workRoot);
            OwnedFiles.EnsureDirectory(root, root); CleanupAbandoned();
        }

        internal void Reserve(object owner, AuthRequest request, string currentVin, CancellationToken cancellation = default(CancellationToken))
        {
            if (owner == null) throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            request.Verify();
            cancellation.ThrowIfCancellationRequested();
            if (!String.Equals(currentVin, request.Vin, StringComparison.OrdinalIgnoreCase) ||
                !Regex.IsMatch(request.Vin, @"\A[A-Za-z0-9]{17}\z"))
                throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
            lock (gate) {
                if (disposed) throw new ObjectDisposedException("TokenReplyRegistry");
                Pending previous;
                if (pending.TryGetValue(owner, out previous) && !previous.Finished)
                    throw new InvalidOperationException(Strings.Get("ErrFinishCurrentReq"));
                if (previous != null) previous.CancellationRegistration.Dispose();
                Pending item = new Pending { Request = request, Cancellation = cancellation };
                pending.Remove(owner); pending.Add(owner, item);
                item.CancellationRegistration = cancellation.Register(delegate {
                    ThreadPool.QueueUserWorkItem(delegate { Cancel(item); });
                });
                if (cancellation.IsCancellationRequested) { Finish(item); cancellation.ThrowIfCancellationRequested(); }
            }
        }

        internal string Attach(object owner, string savedDirectory)
        {
            lock (gate) {
                Pending item = Get(owner);
                item.Cancellation.ThrowIfCancellationRequested();
                if (item.Finished) throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                store.ReadReply(item.Request, savedDirectory);
                item.SavedDirectory = savedDirectory;
                string directory = OwnedFiles.EnsureDirectory(savedDirectory, Path.Combine(savedDirectory, "request-export"));
                item.Cancellation.ThrowIfCancellationRequested();
                return directory;
            }
        }

        internal void Confirm(object owner, string exportDirectory, string nativeRequestPath)
        {
            lock (gate) {
                Pending item = Get(owner);
                item.Cancellation.ThrowIfCancellationRequested();
                if (item.Finished || item.SavedDirectory == null ||
                    !String.Equals(Path.GetFullPath(exportDirectory), Path.Combine(item.SavedDirectory, "request-export"), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
                OwnedFiles.CheckPath(exportDirectory, nativeRequestPath);
                item.Request.Verify();
                if (AuthRequest.Hash(File.ReadAllBytes(nativeRequestPath)) != item.Request.RequestSha256)
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                item.Exported = true;
            }
        }

        internal void FinishCapture(object owner, string exportDirectory, bool completed, string requestId = null)
        {
            if (owner == null) return;
            lock (gate) {
                Pending item;
                if (!pending.TryGetValue(owner, out item) || item.Finished) return;
                if (requestId != null && item.Request.RequestId != requestId) return;
                if (exportDirectory != null && (item.SavedDirectory == null || !String.Equals(Path.GetFullPath(exportDirectory), Path.Combine(item.SavedDirectory, "request-export"), StringComparison.OrdinalIgnoreCase))) return;
                if (item.NativeResultPending) return;
                item.Ready = completed && !item.Cancellation.IsCancellationRequested && item.Exported && item.SavedDirectory != null && exportDirectory != null &&
                    String.Equals(Path.GetFullPath(exportDirectory), Path.Combine(item.SavedDirectory, "request-export"), StringComparison.OrdinalIgnoreCase);
                if (!item.Ready) Finish(item);
            }
        }

        internal bool HasReadyReply(object owner)
        {
            if (owner == null) return false;
            lock (gate) {
                Pending item;
                return !disposed && pending.TryGetValue(owner, out item) &&
                    !item.Finished && !item.InFlight && !item.NativeResultPending && item.Ready && item.SavedDirectory != null &&
                    !item.Cancellation.IsCancellationRequested;
            }
        }

        private void Finish(Pending item)
        {
            item.Finished = true; item.Ready = false; item.NativeResultPending = false; item.NativeResultScope = null;
            nativeResults.Remove(item); item.CancellationRegistration.Dispose();
        }

        private void Cancel(Pending item)
        {
            lock (gate) {
                item.Ready = false;
                if (item.SavedDirectory != null) {
                    try { store.Discard(item.Request, item.SavedDirectory); }
                    catch (IOException) { CleanupFailures++; }
                    catch (UnauthorizedAccessException) { CleanupFailures++; }
                    catch (InvalidOperationException) { CleanupFailures++; }
                }
                if (!item.NativeResultPending) Finish(item);
                foreach (Lease lease in leases.Values.Where(l => l.Pending == item && !l.Parsing).ToArray()) Release(lease.Path);
            }
        }

        private Pending Get(object owner)
        {
            Pending item;
            if (disposed) throw new ObjectDisposedException("TokenReplyRegistry");
            if (owner == null || !pending.TryGetValue(owner, out item))
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            return item;
        }

        internal bool TryAcquire(object owner, Func<string> currentVin, out string path, object resultScope = null, string expectedKind = "SecureToken")
        {
            path = null;
            lock (gate) {
                Pending item;
                if (owner == null) throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
                if (!pending.TryGetValue(owner, out item)) return false;
                if (disposed) throw new ObjectDisposedException("TokenReplyRegistry");
                if (item.Request.Kind != expectedKind) throw new InvalidOperationException(Strings.Get("ErrOpMismatch"));
                item.Cancellation.ThrowIfCancellationRequested();
                if (item.Finished || item.InFlight || item.NativeResultPending || !item.Ready || item.SavedDirectory == null)
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                if (!String.Equals(currentVin(), item.Request.Vin, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
                item.Ready = false;
                if (resultScope != null) {
                    item.NativeResultPending = true; item.NativeResultScope = resultScope; nativeResults.Add(item);
                }
                try {
                    string text = store.ReadReply(item.Request, item.SavedDirectory);
                    byte[] bytes = item.Request.Kind == "ProgrammingProtection" ? ReplyAdapter.ParseProtection(item.Request, text) : ReplyAdapter.ParseToken(item.Request, text);
                    try {
                        Lease lease = Materialize(item, bytes);
                        leases.Add(lease.Path, lease); item.InFlight = true; path = lease.Path; return true;
                    }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
                catch { if (!item.NativeResultPending) Finish(item); throw; }
            }
        }

        internal void CheckParser(object owner, string path, Func<string> currentVin, bool begin)
        {
            lock (gate) {
                Lease lease;
                if (path == null || !leases.TryGetValue(path, out lease)) {
                    if (path != null && Path.GetFullPath(path).StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                    return;
                }
                Pending item = lease.Pending, current;
                item.Cancellation.ThrowIfCancellationRequested();
                if (owner == null || !pending.TryGetValue(owner, out current) || current != item || item.Finished ||
                    !item.InFlight || (begin ? lease.Parsing : !lease.Parsing))
                    throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
                item.Request.Verify();
                if (!String.Equals(currentVin(), item.Request.Vin, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrVehicleMismatch"));
                if (begin) lease.Parsing = true;
            }
        }

        private Lease Materialize(Pending item, byte[] bytes)
        {
            string id = Guid.NewGuid().ToString("N");
            string directory = OwnedFiles.EnsureDirectory(root, Path.Combine(root, id));
            Lease lease = new Lease { Directory = directory, Pending = item };
            try {
                lease.Lock = new FileStream(Path.Combine(directory, "owner.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
                lease.CreatedLock = true;
                string name = "TokenRequest_" + item.Request.Vin + "_" + item.Request.RequestId + "_response.json";
                lease.Path = Path.Combine(directory, name);
                JsonObject markerObj = new JsonObject();
                markerObj["owner"] = JsonValue.FromString("Bridge.IstaManualAuth.ResponseLease");
                markerObj["schemaVersion"] = JsonValue.FromInt64(1);
                markerObj["leaseId"] = JsonValue.FromString(id);
                markerObj["fileName"] = JsonValue.FromString(name);
                byte[] markerBytes = new UTF8Encoding(false).GetBytes(markerObj.ToCompactString());
                using (FileStream stream = new FileStream(Path.Combine(directory, "owner.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None)) { lease.CreatedMarker = true; stream.Write(markerBytes, 0, markerBytes.Length); }
                using (FileStream stream = new FileStream(lease.Path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { lease.CreatedResponse = true; stream.Write(bytes, 0, bytes.Length); }
                lease.ReadLock = new FileStream(lease.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                using (SHA256 sha = SHA256.Create()) {
                    if (BitConverter.ToString(sha.ComputeHash(lease.ReadLock)).Replace("-", "").ToLowerInvariant() != AuthRequest.Hash(bytes))
                        throw new InvalidOperationException(Strings.Get("ErrReplyFileChanged"));
                }
                lease.ReadLock.Position = 0;
                return lease;
            }
            catch {
                if (lease.ReadLock != null) lease.ReadLock.Dispose();
                if (lease.Lock != null) lease.Lock.Dispose();
                DeleteCreatedFiles(lease); throw;
            }
        }

        private void DeleteCreatedFiles(Lease lease)
        {
            try {
                OwnedFiles.CheckPath(root, lease.Directory);
                foreach (string path in new[] { lease.CreatedResponse ? lease.Path : null, lease.CreatedMarker ? Path.Combine(lease.Directory, "owner.json") : null, lease.CreatedLock ? Path.Combine(lease.Directory, "owner.lock") : null }) {
                    if (path == null) continue;
                    OwnedFiles.CheckPath(root, path); File.Delete(path);
                }
                Directory.Delete(lease.Directory, false);
            }
            catch (IOException) { CleanupFailures++; }
            catch (UnauthorizedAccessException) { CleanupFailures++; }
        }

        internal void SelectionFinished(string path, bool success)
        {
            if (!success) Release(path);
        }

        internal bool TryCompleteNativeResult(object owner, object resultScope, out AuthRequest request)
        {
            request = null;
            lock (gate) {
                Pending item;
                if (disposed || owner == null || resultScope == null || !pending.TryGetValue(owner, out item) ||
                    item.Finished || !item.NativeResultPending || item.InFlight || !Object.ReferenceEquals(item.NativeResultScope, resultScope)) return false;
                request = item.Request;
                Finish(item);
                return true;
            }
        }

        internal void FinishNativeImport(object owner, object resultScope)
        {
            lock (gate) {
                Pending item;
                if (disposed || owner == null || resultScope == null || !pending.TryGetValue(owner, out item) ||
                    item.Finished || !item.NativeResultPending || !Object.ReferenceEquals(item.NativeResultScope, resultScope)) return;
                foreach (Lease lease in leases.Values.Where(l => l.Pending == item && !l.Parsing).ToArray()) Release(lease.Path);
                item.NativeResultPending = false; item.NativeResultScope = null; nativeResults.Remove(item);
                if (!item.InFlight) Finish(item);
            }
        }

        internal string GetPendingRequestId(object owner, string expectedKind)
        {
            lock (gate) {
                Pending item;
                return !disposed && owner != null && pending.TryGetValue(owner, out item) && !item.Finished &&
                    item.Request.Kind == expectedKind ? item.Request.RequestId : null;
            }
        }

        internal void FinishPendingCapture(object owner, string requestId, string expectedKind)
        {
            if (owner == null || requestId == null) return;
            lock (gate) {
                Pending item;
                if (disposed || !pending.TryGetValue(owner, out item) || item.Finished ||
                    item.Request.RequestId != requestId || item.Request.Kind != expectedKind || item.InFlight || item.NativeResultPending) return;
                Finish(item);
            }
        }

        internal void Release(string path)
        {
            if (path == null) return;
            lock (gate) {
                Lease lease;
                if (!leases.TryGetValue(path, out lease)) return;
                leases.Remove(path);
                lease.Pending.InFlight = false; lease.Pending.Ready = false;
                if (!lease.Pending.NativeResultPending) Finish(lease.Pending);
                try {
                    if (lease.ReadLock != null) lease.ReadLock.Dispose();
                    OwnedFiles.CheckPath(root, lease.Path);
                    File.Delete(lease.Path);
                }
                catch (IOException) { CleanupFailures++; }
                catch (UnauthorizedAccessException) { CleanupFailures++; }
                finally { lease.Lock.Dispose(); }
                DeleteOwnedDirectory(lease.Directory);
            }
        }

        private void CleanupAbandoned()
        {
            foreach (string directory in Directory.GetDirectories(root)) {
                if (Regex.IsMatch(Path.GetFileName(directory), @"\A[a-f0-9]{32}\z")) DeleteOwnedDirectory(directory);
            }
        }

        private void DeleteOwnedDirectory(string directory)
        {
            try {
                OwnedFiles.CheckPath(root, directory);
                string markerPath = Path.Combine(directory, "owner.json"), lockPath = Path.Combine(directory, "owner.lock");
                OwnedFiles.CheckPath(root, markerPath); OwnedFiles.CheckPath(root, lockPath);
                if (!File.Exists(markerPath) || !File.Exists(lockPath)) return;
                using (FileStream ownerLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) {
                    JsonObject marker = ReplyAdapter.ReadObject(File.ReadAllText(markerPath));
                    JsonNode nameNode = marker["fileName"];
                    string name = nameNode == null || nameNode.Kind != JsonKind.String ? null : nameNode.AsString();
                    JsonNode ownerNode = marker["owner"], schemaNode = marker["schemaVersion"], leaseNode = marker["leaseId"];
                    if (ownerNode == null || ownerNode.Kind != JsonKind.String || ownerNode.AsString() != "Bridge.IstaManualAuth.ResponseLease" ||
                        schemaNode == null || schemaNode.Kind != JsonKind.Integer || schemaNode.AsInt64() != 1 ||
                        leaseNode == null || leaseNode.Kind != JsonKind.String || leaseNode.AsString() != Path.GetFileName(directory) || name == null ||
                        !Regex.IsMatch(name, @"\ATokenRequest_[A-Za-z0-9]{17}_[a-f0-9]{32}_response\.json\z")) return;
                    if (Directory.GetDirectories(directory).Length != 0 || Directory.GetFiles(directory).Any(p =>
                        Path.GetFileName(p) != name && Path.GetFileName(p) != "owner.json" && Path.GetFileName(p) != "owner.lock")) return;
                    string response = Path.Combine(directory, name); OwnedFiles.CheckPath(root, response);
                    File.Delete(response); File.Delete(markerPath);
                }
                File.Delete(lockPath); Directory.Delete(directory, false);
            }
            catch (IOException) { CleanupFailures++; }
            catch (UnauthorizedAccessException) { CleanupFailures++; }
            catch (InvalidOperationException) { CleanupFailures++; }
        }

        public void Dispose()
        {
            lock (gate) {
                if (disposed) return;
                foreach (string path in leases.Keys.ToArray()) Release(path);
                foreach (Pending item in nativeResults.ToArray()) Finish(item);
                disposed = true;
            }
        }
    }
}
