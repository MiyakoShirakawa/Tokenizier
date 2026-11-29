using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;

namespace Bridge.IstaManualAuth
{
    internal enum CaptureAction { Cancelled, Saved, TimedOut }

    internal sealed class CaptureOutcome
    {
        internal CaptureAction Action;
        internal string SessionDirectory;
        internal PreparedReply Reply;
    }

    internal sealed class AuthRequest
    {
        internal readonly string RequestId;
        internal readonly string Kind;
        internal readonly string Payload;
        internal readonly byte[] PayloadBytes;
        internal readonly string Vin;
        internal readonly string DefaultFileName;
        internal readonly string RequestSha256;
        internal readonly DateTime GeneratedAtUtc;

        private AuthRequest(string kind, string text, byte[] bytes, string vin, string fileName)
        {
            RequestId = Guid.NewGuid().ToString("N"); Kind = kind; Payload = text;
            PayloadBytes = (byte[])bytes.Clone(); Vin = vin ?? String.Empty;
            DefaultFileName = Path.GetFileName(fileName); RequestSha256 = Hash(PayloadBytes);
            GeneratedAtUtc = DateTime.UtcNow;
        }

        internal static string Hash(byte[] bytes)
        {
            using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal void Verify()
        {
            if (Hash(PayloadBytes) != RequestSha256) throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
        }

        internal static AuthRequest FromSec4Diag(object value)
        {
            if (value == null || !value.GetType().Name.EndsWith("Sec4DiagRequestData", StringComparison.Ordinal))
                throw new InvalidOperationException(Strings.Get("ErrInvalidRequest"));

            string text = StrictJson.SerializeIndented(value);
            JsonObject model = StrictJson.ParseObject(text);
            JsonNode vinNode = model["vin17"];
            string vin = vinNode != null ? vinNode.AsString() : null;
            return Create("Sec4Diag", text, new UTF8Encoding(false, true).GetBytes(text),
                vin, "ISTA_Sec4DiagRequest.json");
        }

        internal static AuthRequest FromTokenFile(string path, string nativeFileName = null)
        {
            return FromFile(path, nativeFileName, "SecureToken");
        }

        internal static AuthRequest FromSfaFile(string path)
        {
            return FromFile(path, null, "SfaPackage");
        }

        internal static AuthRequest FromProtectionFile(string path, string nativeFileName = null)
        {
            return FromFile(path, nativeFileName, "ProgrammingProtection");
        }

        internal static AuthRequest FromNewFeatureFile(string path, string nativeFileName = null)
        {
            return FromFile(path, nativeFileName, "SfaNewFeature");
        }

        internal static AuthRequest FromKdsFile(string path, string nativeFileName = null)
        {
            return FromFile(path, nativeFileName, "KdsToken");
        }

        internal static AuthRequest FromSecureCodingFile(string path, string vin17, string nativeFileName = null)
        {
            AuthRequest req = FromFile(path, nativeFileName, "SecureCoding");
            if (req == null || string.IsNullOrEmpty(vin17)) return req;
            if (!string.IsNullOrEmpty(req.Vin)) return req;
            string name = string.IsNullOrEmpty(nativeFileName) ? Path.GetFileName(path) : Path.GetFileName(nativeFileName);
            return Create("SecureCoding", req.Payload, req.PayloadBytes, vin17.Trim().ToUpperInvariant(), name);
        }

        internal static AuthRequest FromEcuValidationData(string requestJsonData, string vin17, string nativeFileName = null)
        {
            if (string.IsNullOrEmpty(requestJsonData)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(requestJsonData);
            string fileName = string.IsNullOrEmpty(nativeFileName) ? "ValidationRequest.json" : Path.GetFileName(nativeFileName);
            string vin = string.IsNullOrEmpty(vin17) ? string.Empty : vin17.Trim().ToUpperInvariant();
            return Create("EcuValidation", requestJsonData, bytes, vin, fileName);
        }

        internal static AuthRequest FromFscRequest(string requestJsonText, string vin17, string nativeFileName = null)
        {
            if (string.IsNullOrEmpty(requestJsonText)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(requestJsonText);
            string fileName = string.IsNullOrEmpty(nativeFileName) ? "FscRequest.json" : Path.GetFileName(nativeFileName);
            string vin = string.IsNullOrEmpty(vin17) ? string.Empty : vin17.Trim().ToUpperInvariant();
            return Create("FscActivate", requestJsonText, bytes, vin, fileName);
        }

        internal static AuthRequest FromKdsOffline(string requestJsonText, string vin17, string nativeFileName = null)
        {
            if (string.IsNullOrEmpty(requestJsonText)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(requestJsonText);
            string fileName = string.IsNullOrEmpty(nativeFileName) ? "KdsRequest.json" : Path.GetFileName(nativeFileName);
            string vin = string.IsNullOrEmpty(vin17) ? string.Empty : vin17.Trim().ToUpperInvariant();
            return Create("KdsOffline", requestJsonText, bytes, vin, fileName);
        }

        internal static AuthRequest FromVehicleOrder(string requestJsonText, string vin17, string nativeFileName = null)
        {
            if (string.IsNullOrEmpty(requestJsonText)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(requestJsonText);
            string fileName = string.IsNullOrEmpty(nativeFileName) ? "VehicleOrderRequest.json" : Path.GetFileName(nativeFileName);
            string vin = string.IsNullOrEmpty(vin17) ? string.Empty : vin17.Trim().ToUpperInvariant();
            return Create("VehicleOrder", requestJsonText, bytes, vin, fileName);
        }

        internal static AuthRequest FromBlankRescue(string requestJsonText, string vin17, string nativeFileName = null)
        {
            if (string.IsNullOrEmpty(requestJsonText)) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(requestJsonText);
            string fileName = string.IsNullOrEmpty(nativeFileName) ? "BlankGatewayRescueRequest.json" : Path.GetFileName(nativeFileName);
            string vin = string.IsNullOrEmpty(vin17) ? string.Empty : vin17.Trim().ToUpperInvariant();
            return Create("BlankGatewayRescue", requestJsonText, bytes, vin, fileName);
        }

        private static AuthRequest FromFile(string path, string nativeFileName, string kind)
        {
            FileInfo file = new FileInfo(path);
            if (!file.Exists || file.Length == 0 || file.Length > ReplyFileLoader.MaxPayloadBytes)
                throw new InvalidOperationException(Strings.Get("ErrCannotReadRequest"));

            byte[] bytes = File.ReadAllBytes(file.FullName);
            string text;
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                text = reader.ReadToEnd();
            JsonObject model = StrictJson.ParseObject(text);
            JsonNode vinNode = model["VIN17"] ?? model["vin17"];
            string vin = vinNode != null ? vinNode.AsString() : null;
            return Create(kind, text, bytes, vin, nativeFileName ?? file.Name);
        }

        internal static AuthRequest Create(string kind, string text, byte[] bytes, string vin, string fileName)
        {
            return new AuthRequest(kind, text, bytes, vin, fileName);
        }
    }

    internal sealed class CaptureStore
    {
        private const int MaxRetainedSessions = 64;
        private static readonly TimeSpan DefaultMaxSessionAge = TimeSpan.FromHours(24);
        private static readonly TimeSpan ActiveGraceWindow = TimeSpan.FromMinutes(30);
        private static readonly object discardGate = new object();
        private readonly string root;

        internal static string OverrideRootForTest { get; set; }

        internal CaptureStore(string rootPath) { root = Path.GetFullPath(rootPath); }

        internal static string DefaultRoot
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(OverrideRootForTest)) {
                    return Path.GetFullPath(OverrideRootForTest.Trim());
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "Sessions");
            }
        }

        internal static string DefaultWorkRoot
        {
            get
            {
                if (!String.IsNullOrWhiteSpace(OverrideRootForTest)) {
                    string sessionsRoot = DefaultRoot;
                    string parent = Path.GetDirectoryName(sessionsRoot);
                    return Path.Combine(String.IsNullOrEmpty(parent) ? sessionsRoot : parent, "Work");
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "Work");
            }
        }

        internal string Save(AuthRequest request, string reply)
        {
            return Save(request, reply, null);
        }

        internal string Save(AuthRequest request, string reply, Action validateBeforeCommit)
        {
            if (request == null || String.IsNullOrWhiteSpace(reply) || reply.Length > ReplyFileLoader.MaxPayloadBytes * 3L)
                throw new InvalidOperationException(Strings.Get("ErrReplyEmpty"));
            request.Verify();
            Guid id;
            if (!Guid.TryParseExact(request.RequestId, "N", out id))
                throw new InvalidOperationException(Strings.Get("ErrRequestExpired"));

            byte[] replyBytes = new UTF8Encoding(false, true).GetBytes(reply);
            byte[] requestBytes = request.PayloadBytes;
            byte[] entropy = ReplyEntropy(request);
            byte[] protectedReply;
            try { protectedReply = ProtectedData.Protect(replyBytes, entropy, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(replyBytes, 0, replyBytes.Length); }

            OwnedFiles.EnsureDirectory(root, root);
            PruneStaleSessionsInternal(DefaultMaxSessionAge, MaxRetainedSessions, true);
            string directory = Path.Combine(root, id.ToString("N"));
            if (Directory.Exists(directory)) throw new IOException(Strings.Get("ErrDuplicateSave"));
            OwnedFiles.EnsureDirectory(root, directory);
            try {
                WriteNew(Path.Combine(directory, "request.json"), requestBytes);
                WriteNew(Path.Combine(directory, "reply.dpapi"), protectedReply);
                JsonObject meta = new JsonObject();
                meta["schemaVersion"] = JsonValue.FromInt64(3);
                meta["requestId"] = JsonValue.FromString(request.RequestId);
                meta["kind"] = JsonValue.FromString(request.Kind);
                meta["vin"] = JsonValue.FromString(request.Vin);
                meta["createdAtUtc"] = JsonValue.FromString(DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                meta["generatedAtUtc"] = JsonValue.FromString(request.GeneratedAtUtc.ToString("o", CultureInfo.InvariantCulture));
                meta["nativeFileName"] = JsonValue.FromString(request.DefaultFileName);
                meta["requestSha256"] = JsonValue.FromString(request.RequestSha256);
                meta["replyProtection"] = JsonValue.FromString("DPAPI.CurrentUser");
                meta["authenticationCompleted"] = JsonValue.FromBoolean(false);
                WriteNew(Path.Combine(directory, "session.json"), new UTF8Encoding(false).GetBytes(meta.ToIndentedString()));
                if (validateBeforeCommit != null) validateBeforeCommit();
                return directory;
            }
            catch {
                foreach (string name in new[] { "session.json", "reply.dpapi", "request.json" }) {
                    string ownedFile = Path.Combine(directory, name);
                    if (File.Exists(ownedFile)) File.Delete(ownedFile);
                }
                Directory.Delete(directory, false);
                throw;
            }
            finally { Array.Clear(protectedReply, 0, protectedReply.Length); }
        }

        internal void PruneStaleSessions(TimeSpan maxAge, int maxCount)
        {
            PruneStaleSessionsInternal(maxAge, maxCount, false);
        }

        private void PruneStaleSessionsInternal(TimeSpan maxAge, int maxCount, bool respectGraceWindow)
        {
            if (!Directory.Exists(root)) return;
            lock (discardGate) {
                try {
                    OwnedFiles.CheckPath(root, root);
                    string[] subDirs = Directory.GetDirectories(root);
                    DateTime nowUtc = DateTime.UtcNow;
                    List<KeyValuePair<string, DateTime>> owned = new List<KeyValuePair<string, DateTime>>();
                    for (int i = 0; i < subDirs.Length; i++) {
                        string dir = subDirs[i];
                        string leaf = Path.GetFileName(dir);
                        Guid parsedId;
                        if (!Guid.TryParseExact(leaf, "N", out parsedId)) continue;
                        DateTime createdUtc;
                        if (!IsOwnedCaptureSessionDirectory(dir, out createdUtc)) continue;
                        owned.Add(new KeyValuePair<string, DateTime>(dir, createdUtc));
                    }
                    owned.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b) {
                        return b.Value.CompareTo(a.Value);
                    });

                    int effectiveMax = maxCount < 0 ? 0 : maxCount;
                    for (int i = 0; i < owned.Count; i++) {
                        TimeSpan age = nowUtc - owned[i].Value;
                        if (respectGraceWindow && age < ActiveGraceWindow && age <= maxAge) {
                            continue;
                        }
                        if (age > maxAge || i >= effectiveMax) {
                            TryDeleteOwnedSessionDirectory(owned[i].Key);
                        }
                    }
                }
                catch (Exception) { }
            }
        }

        private bool IsOwnedCaptureSessionDirectory(string dir, out DateTime createdUtc)
        {
            createdUtc = DateTime.MinValue;
            try {
                OwnedFiles.CheckPath(root, dir);
                string metaPath = Path.Combine(dir, "session.json");
                OwnedFiles.CheckPath(root, metaPath);
                if (!File.Exists(metaPath)) return false;
                FileInfo mfi = new FileInfo(metaPath);
                if (!mfi.Exists || mfi.Length <= 0 || mfi.Length > 65536 || (mfi.Attributes & FileAttributes.ReparsePoint) != 0) {
                    return false;
                }
                createdUtc = mfi.LastWriteTimeUtc;
                JsonObject meta = StrictJson.ParseObject(File.ReadAllText(metaPath, Encoding.UTF8));
                JsonNode protNode = meta["replyProtection"];
                if (protNode == null || protNode.AsString() != "DPAPI.CurrentUser") return false;
                JsonNode createdNode = meta["createdAtUtc"];
                DateTime parsedCreated;
                if (createdNode != null && createdNode.AsString() != null &&
                    DateTime.TryParse(createdNode.AsString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out parsedCreated)) {
                    createdUtc = parsedCreated;
                }
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        private void TryDeleteOwnedSessionDirectory(string dir)
        {
            try {
                OwnedFiles.CheckPath(root, dir);
                if (!Directory.Exists(dir)) return;
                string exports = Path.Combine(dir, "request-export");
                if (Directory.Exists(exports)) {
                    OwnedFiles.CheckPath(root, exports);
                    if (Directory.GetFileSystemEntries(exports).Length > 0) return;
                    Directory.Delete(exports, false);
                }
                foreach (string name in new[] { "session.json", "reply.dpapi", "request.json" }) {
                    string file = Path.Combine(dir, name);
                    if (File.Exists(file)) {
                        OwnedFiles.CheckPath(root, file);
                        File.Delete(file);
                    }
                }
                if (Directory.GetFileSystemEntries(dir).Length == 0) {
                    Directory.Delete(dir, false);
                }
            }
            catch (Exception) { }
        }

        internal void Discard(AuthRequest request, string directory)
        {
            if (directory == null) return;
            string expected = Path.Combine(root, request.RequestId);
            if (!String.Equals(Path.GetFullPath(directory), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            lock (discardGate) try {
                OwnedFiles.CheckPath(root, expected);
                if (!Directory.Exists(expected)) return;
                foreach (string name in new[] { "session.json", "reply.dpapi", "request.json" }) {
                    string path = Path.Combine(expected, name); OwnedFiles.CheckPath(root, path); File.Delete(path);
                }
                string exports = Path.Combine(expected, "request-export");
                OwnedFiles.CheckPath(root, exports);
                if (Directory.Exists(exports) && Directory.GetFileSystemEntries(exports).Length == 0) Directory.Delete(exports, false);
                if (Directory.GetFileSystemEntries(expected).Length == 0) Directory.Delete(expected, false);
            } catch (DirectoryNotFoundException) { }
        }

        internal static void ExportRequest(AuthRequest request, string path)
        {
            request.Verify();
            string full = Path.GetFullPath(path);
            string root = Path.GetPathRoot(full);
            string dir = Path.GetDirectoryName(full);
            while (!String.IsNullOrEmpty(dir) && !String.Equals(dir, root, StringComparison.OrdinalIgnoreCase)) {
                if (Directory.Exists(dir) && (new DirectoryInfo(dir).Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Reparse point rejected in export path: " + dir);
                string parent = Path.GetDirectoryName(dir);
                if (String.Equals(parent, dir, StringComparison.OrdinalIgnoreCase)) break;
                dir = parent;
            }
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse point rejected in export target: " + full);
            using (FileStream stream = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None))
                stream.Write(request.PayloadBytes, 0, request.PayloadBytes.Length);
        }

        internal string ReadReply(AuthRequest request, string directory)
        {
            request.Verify();
            string expected = Path.Combine(root, request.RequestId);
            if (!String.Equals(Path.GetFullPath(directory), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            OwnedFiles.CheckPath(root, expected);
            string input = Path.Combine(expected, "request.json"), protectedFile = Path.Combine(expected, "reply.dpapi");
            OwnedFiles.CheckPath(root, input); OwnedFiles.CheckPath(root, protectedFile);
            string metadataPath = Path.Combine(expected, "session.json"); OwnedFiles.CheckPath(root, metadataPath);
            JsonObject metadata = StrictJson.ParseObject(File.ReadAllText(metadataPath));
            JsonNode schema = metadata["schemaVersion"];
            if (schema == null || schema.Kind != JsonKind.Integer || schema.AsInt64() != 3 ||
                (metadata["requestId"] != null ? metadata["requestId"].AsString() : null) != request.RequestId ||
                (metadata["requestSha256"] != null ? metadata["requestSha256"].AsString() : null) != request.RequestSha256 ||
                (metadata["kind"] != null ? metadata["kind"].AsString() : null) != request.Kind ||
                (metadata["vin"] != null ? metadata["vin"].AsString() : null) != request.Vin ||
                AuthRequest.Hash(File.ReadAllBytes(input)) != request.RequestSha256)
                throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            byte[] entropy = ReplyEntropy(request);
            byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(protectedFile), entropy, DataProtectionScope.CurrentUser);
            try { return new UTF8Encoding(false, true).GetString(clear); }
            finally { Array.Clear(clear, 0, clear.Length); }
        }

        private static void WriteNew(string path, byte[] bytes)
        {
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] ReplyEntropy(AuthRequest request)
        {
            using (SHA256 sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(
                "Bridge.IstaManualAuth.Reply.v3\n" + request.RequestId + "\n" + request.RequestSha256));
        }
    }

    public static class EntryPoints
    {
        private static int active;
        private static readonly Sec4DiagResultRegistry sec4DiagResults = new Sec4DiagResultRegistry();
        private static readonly ConditionalWeakTable<object, AbortState> directAborts = new ConditionalWeakTable<object, AbortState>();
        private sealed class AbortState { internal bool Aborted; }
        internal delegate CaptureOutcome CaptureHandler(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare);
        private static readonly Lazy<TokenReplyRegistry> tokenRegistry = new Lazy<TokenReplyRegistry>(delegate {
            TokenReplyRegistry registry = new TokenReplyRegistry(new CaptureStore(CaptureStore.DefaultRoot), CaptureStore.DefaultWorkRoot);
            AppDomain.CurrentDomain.ProcessExit += delegate { registry.Dispose(); };
            return registry;
        });

        private static void DiscardQuietly(CaptureStore store, AuthRequest request, string sessionDirectory)
        {
            if (store == null || request == null || String.IsNullOrEmpty(sessionDirectory)) return;
            try {
                store.Discard(request, sessionDirectory);
            }
            catch (Exception) { }
        }

        public static object ReceiveSec4Diag(object request, object handler, object deviceOrVin, string route, Type responseWrapperType)
        {
            if (handler == null || deviceOrVin == null) throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            AuthRequest captured = AuthRequest.FromSec4Diag(request);
            Func<string> readKey = delegate {
                string profile;
                NativeResultReader.TryReadString(request, "CertReqProfile", out profile);
                object pop = NativeResultReader.GetPropertyOrNull(request, "ProofOfPossession");
                object key = null;
                if (profile == "crp_subCA_4ISTA") {
                    object pair = NativeResultReader.GetPropertyOrNull(handler, "IstaKeyPair");
                    key = NativeResultReader.GetPropertyOrNull(pair, "Public");
                } else if (profile == "crp_PERS_Workshop_4_CUST_Programming") {
                    if (pop != null) {
                        object pair = NativeResultReader.GetPropertyOrNull(handler, "IstaKeyPair");
                        key = NativeResultReader.GetPropertyOrNull(pair, "Public");
                    } else {
                        key = NativeResultReader.GetPropertyOrNull(handler, "EdiabasPublicKey");
                    }
                }
                if (key == null) throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                return EncodeSubjectPublicKeyInfoBase64(key);
            };
            Func<string> readVin = delegate {
                string s = deviceOrVin as string;
                if (s != null) return s;
                string vin;
                if (NativeResultReader.TryReadString(deviceOrVin, "VIN", out vin) && !String.IsNullOrEmpty(vin)) return vin;
                if (NativeResultReader.TryReadString(deviceOrVin, "VIN17", out vin) && !String.IsNullOrEmpty(vin)) return vin;
                return String.Empty;
            };
            Action check = delegate {
                if (AuthRequest.FromSec4Diag(request).RequestSha256 != captured.RequestSha256)
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            };
            Action<AuthRequest, Action> binder = null;
            if (!(deviceOrVin is string)) {
                binder = delegate(AuthRequest value, Action verify) {
                    try {
                        sec4DiagResults.BindCurrent(value, deviceOrVin, handler, delegate(object candidate) {
                            verify();
                            string vin;
                            return candidate != null &&
                                NativeResultReader.TryReadString(candidate, "VIN", out vin) &&
                                String.Equals(vin, value.Vin, StringComparison.OrdinalIgnoreCase);
                        });
                    }
                    catch (Exception) { }
                };
            }
            CaptureStore secStore = new CaptureStore(CaptureStore.DefaultRoot);
            try {
                return ExchangeSec4Diag(captured, route, readVin, readKey, check, secStore, Show, binder, responseWrapperType);
            }
            finally {
                DiscardQuietly(secStore, captured, Path.Combine(CaptureStore.DefaultRoot, captured.RequestId));
            }
        }

        private static string EncodeSubjectPublicKeyInfoBase64(object asymmetricKeyParameter)
        {
            Type factoryType = asymmetricKeyParameter.GetType().Assembly.GetType("Org.BouncyCastle.X509.SubjectPublicKeyInfoFactory", true);
            MethodInfo createMethod = null;
            foreach (MethodInfo candidate in factoryType.GetMethods(BindingFlags.Public | BindingFlags.Static)) {
                if (candidate.Name == "CreateSubjectPublicKeyInfo" && candidate.GetParameters().Length == 1) {
                    createMethod = candidate;
                    break;
                }
            }
            if (createMethod == null) throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            object spki = createMethod.Invoke(null, new[] { asymmetricKeyParameter });
            MethodInfo getDer = spki.GetType().GetMethod("GetDerEncoded", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            byte[] der = (byte[])getDer.Invoke(spki, null);
            return Convert.ToBase64String(der);
        }

        internal static object ExchangeSec4Diag(AuthRequest request, string route,
            Func<string> currentVin, Func<string> currentKey, Action checkRequest, CaptureStore store, CaptureHandler capture,
            Action<AuthRequest, Action> bindContext = null, Type responseWrapperType = null)
        {
            JsonNode pkNode = ReplyAdapter.ReadObject(request.Payload)["publicKey"];
            string expectedKey = pkNode != null ? pkNode.AsString() : null;
            Action verify = delegate {
                request.Verify(); checkRequest();
                if (String.IsNullOrEmpty(expectedKey) ||
                    !String.Equals(request.Vin, currentVin(), StringComparison.OrdinalIgnoreCase) ||
                    AuthRequest.Hash(Convert.FromBase64String(expectedKey)) != AuthRequest.Hash(Convert.FromBase64String(currentKey())))
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            };
            verify();
            if (bindContext != null) bindContext(request, verify);
            CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                verify();
                Sec4DiagReplyPayload payload = ReplyAdapter.ParseSec4DiagPayload(request, text, route);
                object hydrated = responseWrapperType != null ? ReplyAdapter.HydrateSec4DiagResponse(payload, responseWrapperType) : payload;
                return new PreparedReply { CertificatePayload = payload, CertificateResponse = hydrated };
            }, capture);
            try {
                verify();
                if (outcome.Reply == null || outcome.Reply.CertificatePayload == null)
                    throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                return responseWrapperType != null
                    ? ReplyAdapter.HydrateSec4DiagResponse(outcome.Reply.CertificatePayload, responseWrapperType)
                    : outcome.Reply.CertificatePayload;
            }
            catch { store.Discard(request, outcome.SessionDirectory); throw; }
        }

        public static string ReceiveDirectSfaReply(string requestFilePath, string originalRequest, object session, bool isKdsToken, int serviceType,
            out bool succeeded, out string errorCode, out string errorMessage)
        {
            succeeded = false;
            errorCode = String.Empty;
            errorMessage = String.Empty;
            ConsumeDirectReplyAborted(session);
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();
                AuthRequest request;
                Func<AuthRequest, string, byte[]> parse;
                if (isKdsToken) {
                    request = AuthRequest.FromKdsFile(requestFilePath);
                    parse = ReplyAdapter.ParseKdsToken;
                } else if (serviceType == 6) {
                    request = AuthRequest.FromProtectionFile(requestFilePath);
                    parse = ReplyAdapter.ParseProtection;
                } else if (serviceType == 23) {
                    request = AuthRequest.FromNewFeatureFile(requestFilePath);
                    parse = ReplyAdapter.ParseNewFeature;
                } else {
                    request = AuthRequest.FromTokenFile(requestFilePath);
                    parse = ReplyAdapter.ParseToken;
                }
                if (originalRequest != null && !String.Equals(request.Payload, originalRequest, StringComparison.Ordinal))
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                CaptureStore directStore = new CaptureStore(CaptureStore.DefaultRoot);
                try {
                    string reply = ExchangeFileReply(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                        directStore,
                        delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); },
                        parse);
                    succeeded = true;
                    return reply;
                }
                finally {
                    DiscardQuietly(directStore, request, Path.Combine(CaptureStore.DefaultRoot, request.RequestId));
                }
            }
            catch (TimeoutException ex) {
                RecordDirectAbort(session);
                errorCode = "Timeout";
                errorMessage = ex.Message;
                return String.Empty;
            }
            catch (OperationCanceledException ex) {
                RecordDirectAbort(session);
                errorCode = "UserCanceled";
                errorMessage = ex.Message;
                return String.Empty;
            }
            catch (Exception ex) {
                errorCode = "AdapterError";
                errorMessage = ex.Message;
                return String.Empty;
            }
        }

        private static readonly ConditionalWeakTable<object, AbortState> secureCodingAborts = new ConditionalWeakTable<object, AbortState>();
        private static readonly ConditionalWeakTable<object, AbortState> ecuValidationAborts = new ConditionalWeakTable<object, AbortState>();
        private static readonly ConditionalWeakTable<object, AbortState> fscAborts = new ConditionalWeakTable<object, AbortState>();

        private static void RecordDirectAbort(object session)
        {
            RecordAbortFlag(directAborts, session);
        }

        public static bool ConsumeDirectReplyAborted(object session)
        {
            return ConsumeAbortFlag(directAborts, session);
        }

        public static bool ConsumeSecureCodingAborted(object session)
        {
            return ConsumeAbortFlag(secureCodingAborts, session);
        }

        public static bool ConsumeFscAborted(object session)
        {
            return ConsumeAbortFlag(fscAborts, session);
        }

        public static bool ConsumeEcuValidationAborted(object session)
        {
            return ConsumeAbortFlag(ecuValidationAborts, session);
        }

        private static void RecordAbortFlag(ConditionalWeakTable<object, AbortState> table, object session)
        {
            if (session == null) return;
            AbortState state = table.GetValue(session, delegate { return new AbortState(); });
            lock (state) state.Aborted = true;
        }

        private static bool ConsumeAbortFlag(ConditionalWeakTable<object, AbortState> table, object session)
        {
            if (session == null) return false;
            AbortState state;
            if (!table.TryGetValue(session, out state)) return false;
            lock (state) {
                bool was = state.Aborted;
                state.Aborted = false;
                return was;
            }
        }

        public static bool HasReadyTokenReply(object session)
        {
            return tokenRegistry.IsValueCreated && tokenRegistry.Value.HasReadyReply(session);
        }

        public static string CaptureTokenFile(string path, string nativeFileName, object session, bool isBackground)
        {
            if (isBackground) return null;
            CancellationToken cancellation = SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request = ProtectionCaptureScope.IsCurrent(session) ? AuthRequest.FromProtectionFile(path, nativeFileName) : AuthRequest.FromTokenFile(path, nativeFileName);
            TokenReplyRegistry registry = tokenRegistry.Value;
            return ExchangeToken(request, session, delegate { return SessionVin(session); }, cancellation, new CaptureStore(CaptureStore.DefaultRoot), registry,
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); });
        }

        public static string ReceiveSfaReply(string requestFilePath, string originalRequest, object session)
        {
            CancellationToken cancellation = SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request = AuthRequest.FromSfaFile(requestFilePath);
            if (!String.Equals(request.Payload, originalRequest, StringComparison.Ordinal))
                throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            CaptureStore sfaStore = new CaptureStore(CaptureStore.DefaultRoot);
            try {
                return ExchangeSfa(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                    sfaStore,
                    delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); });
            }
            finally {
                DiscardQuietly(sfaStore, request, Path.Combine(CaptureStore.DefaultRoot, request.RequestId));
            }
        }

        public static object BeginProtectionCapture(object session) { return ProtectionCaptureScope.Begin(session); }
        public static void EndProtectionCapture(object scope) { ProtectionCaptureScope.End(scope); }

        public static string ReceiveProtectionReply(string requestFilePath, object session)
        {
            CancellationToken cancellation = SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request = AuthRequest.FromProtectionFile(requestFilePath);
            CaptureStore protStore = new CaptureStore(CaptureStore.DefaultRoot);
            try {
                return ExchangeProtection(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                    protStore,
                    delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); });
            }
            finally {
                DiscardQuietly(protStore, request, Path.Combine(CaptureStore.DefaultRoot, request.RequestId));
            }
        }

        public static object ReceiveSecureCodingReply(string requestJsonFilePath, object session, Type responseType, Type boolResultType)
        {
            return ExecuteSecureCodingReply(requestJsonFilePath, session, responseType, boolResultType,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static object ExecuteSecureCodingReply(string requestJsonFilePath, object session, Type responseType, Type boolResultType,
            CaptureStore store, CaptureHandler capture)
        {
            ConsumeAbortFlag(secureCodingAborts, session);
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();
                string vin = SessionVin(session);
                AuthRequest request = AuthRequest.FromSecureCodingFile(requestJsonFilePath, vin);
                if (request == null) throw new InvalidOperationException(Strings.Get("ErrCannotReadRequest"));

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    if (AuthRequest.Hash(File.ReadAllBytes(requestJsonFilePath)) != request.RequestSha256)
                        throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    return new PreparedReply { SecureCodingPayload = ReplyAdapter.ParseSecureCoding(request, text) };
                }, capture);

                try {
                    verify();
                    if (outcome.Reply == null || outcome.Reply.SecureCodingPayload == null)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    object responseObj = HydrateSecureCodingResponse(outcome.Reply.SecureCodingPayload, responseType);
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    return BuildNativeBoolResult(boolResultType, true, responseObj, 200, null, 0, null);
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException ex) {
                RecordAbortFlag(secureCodingAborts, session);
                return BuildNativeBoolResult(boolResultType, false, null, 0, "ERR-00004", 12, ex.Message);
            }
            catch (TimeoutException ex) {
                RecordAbortFlag(secureCodingAborts, session);
                return BuildNativeBoolResult(boolResultType, false, null, 0, "ERR-00004", 12, ex.Message);
            }
            catch (Exception ex) {
                return BuildNativeBoolResult(boolResultType, false, null, 0, "SCB-00000", 65, ex.Message);
            }
        }

        public static object ReceiveEcuValidationReply(string requestJsonData, object session, Type boolResultType)
        {
            return ExecuteEcuValidationReply(requestJsonData, session, boolResultType,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static object ExecuteEcuValidationReply(string requestJsonData, object session, Type boolResultType,
            CaptureStore store, CaptureHandler capture)
        {
            ConsumeEcuValidationAborted(session);
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();
                string vin = SessionVin(session);
                AuthRequest request = AuthRequest.FromEcuValidationData(requestJsonData, vin);
                if (request == null) throw new InvalidOperationException(Strings.Get("ErrCannotReadRequest"));

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    return new PreparedReply { EcuValidationJsonText = ReplyAdapter.ParseEcuValidation(request, text) };
                }, capture);

                try {
                    verify();
                    if (outcome.Reply == null || String.IsNullOrEmpty(outcome.Reply.EcuValidationJsonText))
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    return BuildNativeBoolResult(boolResultType, true, outcome.Reply.EcuValidationJsonText, 200, null, 0, null);
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException ex) {
                RecordAbortFlag(ecuValidationAborts, session);
                return BuildNativeBoolResult(boolResultType, false, null, 0, "ERR-00004", 12, ex.Message);
            }
            catch (TimeoutException ex) {
                RecordAbortFlag(ecuValidationAborts, session);
                return BuildNativeBoolResult(boolResultType, false, null, 0, "ERR-00004", 12, ex.Message);
            }
            catch (Exception ex) {
                return BuildNativeBoolResult(boolResultType, false, null, 0, "EVS-00001", 17, ex.Message);
            }
        }

        private static readonly object kdsStageGate = new object();
        private static readonly System.Collections.Generic.Dictionary<string, string> kdsStagedFiles =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static object TryCollectRepFscFromWatch(object fscImportService, object session, Type ifscProvidedType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return CollectRepFscFromDirectory(fscImportService, session, ifscProvidedType, watchDir);
        }

        internal static object CollectRepFscFromDirectory(object fscImportService, object session, Type ifscProvidedType, string watchDirectory)
        {
            string vin17 = null;
            try { vin17 = SessionVin(session); }
            catch (Exception) { vin17 = null; }

            if (VehicleBagStore.IsValidVin17(vin17)) {
                System.Collections.IList bagList = CollectRepFscFromBagFiles(
                    fscImportService, session, ifscProvidedType, vin17);
                if (bagList.Count > 0) {
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "FscActivate");
                    return bagList;
                }
            }

            System.Collections.IList watchList = CollectRepFscFromDirectories(
                fscImportService, session, ifscProvidedType, new[] { watchDirectory });
            if (watchList.Count > 0 && !String.IsNullOrEmpty(vin17)) {
                WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "FscActivate");
            }
            return watchList;
        }

        private static System.Collections.IList CollectRepFscFromDirectories(object fscImportService, object session, Type ifscProvidedType, string[] directories)
        {
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            if (directories == null || directories.Length == 0)
                return resultList;

            List<string> validDirs = new List<string>();
            for (int i = 0; i < directories.Length; i++) {
                string directory = directories[i];
                if (String.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) continue;
                try {
                    EnsureNoReparseAncestors(directory);
                    DirectoryInfo di = new DirectoryInfo(directory);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    validDirs.Add(directory);
                }
                catch (Exception) { }
            }
            if (validDirs.Count == 0)
                return resultList;

            if (fscImportService == null) {
                string sessionVin;
                try { sessionVin = SessionVin(session); }
                catch (Exception) { return resultList; }
                List<FscImportReplyItem> combined = new List<FscImportReplyItem>();
                Dictionary<string, int> byKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int d = 0; d < validDirs.Count; d++) {
                    FscImportReplyItem[] items = CollectAllMatchingFscsFromDirectory(validDirs[d], sessionVin, session, false);
                    MergeDedupedFscItems(combined, byKey, items);
                }
                AppendHydratedFscItems(resultList, combined.ToArray(), ifscProvidedType);
                return resultList;
            }

            string requestJson;
            string vin17;
            System.Collections.Generic.Dictionary<string, string> neededDiagByKey;
            BuildFscRequestPayload(fscImportService, session, false, out requestJson, out vin17, out neededDiagByKey);
            if (neededDiagByKey.Count == 0)
                return resultList;

            AuthRequest request = AuthRequest.FromFscRequest(requestJson, vin17);
            if (request == null) return resultList;

            System.Collections.Generic.List<FscImportReplyItem> collected = new System.Collections.Generic.List<FscImportReplyItem>();
            System.Collections.Generic.HashSet<string> matchedKeys = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int d = 0; d < validDirs.Count; d++) {
                FscImportReplyItem[] raw = CollectFscsMatchingRequestFromDirectory(validDirs[d], request);
                for (int k = 0; k < raw.Length; k++) {
                    string id = raw[k].ApplicationNoHex + raw[k].UpgradeIndexHex;
                    if (!neededDiagByKey.ContainsKey(id) || !matchedKeys.Add(id)) continue;
                    ApplyNeededDiagAddress(raw[k], neededDiagByKey[id]);
                    collected.Add(raw[k]);
                }
            }

            AppendHydratedFscItems(resultList, collected.ToArray(), ifscProvidedType);
            return resultList;
        }

        private static void MergeDedupedFscItems(List<FscImportReplyItem> target, Dictionary<string, int> indexByKey, FscImportReplyItem[] incoming)
        {
            if (incoming == null) return;
            for (int i = 0; i < incoming.Length; i++) {
                FscImportReplyItem item = incoming[i];
                if (item == null) continue;
                string key = item.ApplicationNoHex + item.UpgradeIndexHex;
                int prevIdx;
                if (!indexByKey.TryGetValue(key, out prevIdx)) {
                    indexByKey[key] = target.Count;
                    target.Add(item);
                } else if ((target[prevIdx].CertBytes == null || target[prevIdx].CertBytes.Length == 0) &&
                           item.CertBytes != null && item.CertBytes.Length > 0) {
                    target[prevIdx] = item;
                }
            }
        }

        public static object ReceiveSingleFsc(object fscImportService, object session, string applicationNo, string upgradeIndex, Type ifscProvidedType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteSingleFsc(fscImportService, session, applicationNo, upgradeIndex, ifscProvidedType,
                watchDir, new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static object ExecuteSingleFsc(object fscImportService, object session, string applicationNo, string upgradeIndex, Type ifscProvidedType,
            string watchDirectory, CaptureStore store, CaptureHandler capture)
        {
            ConsumeAbortFlag(fscAborts, session);
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();

                FscImportReplyItem matched = ObtainSingleFscItem(session, applicationNo, upgradeIndex, "ActivateHeadUnit",
                    watchDirectory, store, capture, cancellation);
                if (matched == null)
                    return resultList;

                FscImportReplyItem hydratedItem = AlignApplicationNoForNative(matched, applicationNo);
                AppendHydratedFscItems(resultList, new[] { hydratedItem }, ifscProvidedType);
                return resultList;
            }
            catch (OperationCanceledException) {
                RecordAbortFlag(fscAborts, session);
                return resultList;
            }
            catch (TimeoutException) {
                RecordAbortFlag(fscAborts, session);
                return resultList;
            }
            catch (Exception) {
                return resultList;
            }
        }

        public static string RefreshRefurbishFsc(object fscImportService, object session, string appId, string upgradeIdx, string type, Type ifscProvidedType, out object listObj)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteRefreshRefurbishFsc(fscImportService, session, appId, upgradeIdx, type, ifscProvidedType, out listObj,
                watchDir, new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static string ExecuteRefreshRefurbishFsc(object fscImportService, object session, string appId, string upgradeIdx, string type, Type ifscProvidedType,
            out object listObj, string watchDirectory, CaptureStore store, CaptureHandler capture)
        {
            ConsumeAbortFlag(fscAborts, session);
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            listObj = resultList;
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();

                string vin17 = SessionVin(session);
                AuthRequest request = BuildSingleFscRequest(vin17, appId, upgradeIdx, "ActivateHeadUnit", false);
                if (request == null) return "CANCELLED";

                FscImportReplyItem bagMatch = TryCollectSingleFscFromBag(vin17, request, appId, upgradeIdx);
                if (bagMatch != null) {
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "FscActivate");
                    AppendHydratedFscItems(resultList, new[] { AlignApplicationNoForNative(bagMatch, appId) }, ifscProvidedType);
                    listObj = resultList;
                    return null;
                }

                FscImportReplyItem watchMatch = TryCollectSingleFscFromDirectory(watchDirectory, request, appId, upgradeIdx);
                if (watchMatch != null) {
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "FscActivate");
                    AppendHydratedFscItems(resultList, new[] { AlignApplicationNoForNative(watchMatch, appId) }, ifscProvidedType);
                    listObj = resultList;
                    return null;
                }

                if (String.Equals(type, "REF", StringComparison.OrdinalIgnoreCase))
                    return "NOT_IN_WATCH";

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    return new PreparedReply { FscItems = ReplyAdapter.ParseFscImport(request, text) };
                }, capture);

                try {
                    verify();
                    FscImportReplyItem best = SelectHighestUpgradeCandidate(outcome.Reply != null ? outcome.Reply.FscItems : null, appId, upgradeIdx);
                    if (best == null) throw new InvalidOperationException(Strings.Get("ErrFscMismatch"));
                    AppendHydratedFscItems(resultList, new[] { AlignApplicationNoForNative(best, appId) }, ifscProvidedType);
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    listObj = resultList;
                    return null;
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException) {
                RecordAbortFlag(fscAborts, session);
                listObj = CreateTypedFscList(ifscProvidedType);
                return "CANCELLED";
            }
            catch (TimeoutException) {
                RecordAbortFlag(fscAborts, session);
                listObj = CreateTypedFscList(ifscProvidedType);
                return "CANCELLED";
            }
            catch (Exception) {
                listObj = CreateTypedFscList(ifscProvidedType);
                return "CANCELLED";
            }
        }

        public static string ReceiveKdsOfflineReplyPath(object session)
        {
            return ExecuteKdsOfflineReplyPath(session,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                },
                CaptureStore.DefaultRoot);
        }

        internal static string ExecuteKdsOfflineReplyPath(object session, CaptureStore store, CaptureHandler capture, string stagingRoot)
        {
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();
                string vin17 = SessionVin(session);
                string requestJson = "{\"vin17\":\"" + EscapeJsonText(vin17) + "\",\"flow\":\"KdsOffline\"}";
                AuthRequest request = AuthRequest.FromKdsOffline(requestJson, vin17);
                if (request == null) throw new InvalidOperationException(Strings.Get("ErrInvalidRequest"));

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    return new PreparedReply { KdsOfflineZipBytes = ReplyAdapter.ParseKdsOfflineArchive(request, text) };
                }, capture);

                try {
                    verify();
                    if (outcome.Reply == null || outcome.Reply.KdsOfflineZipBytes == null || outcome.Reply.KdsOfflineZipBytes.Length == 0)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    string staged = StageKdsReplyZip(stagingRoot, vin17, outcome.Reply.KdsOfflineZipBytes);
                    try {
                        if (outcome.SessionDirectory != null) store.Discard(request, outcome.SessionDirectory);
                    }
                    catch (Exception) { }
                    return staged;
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException) {
                return null;
            }
            catch (TimeoutException) {
                return null;
            }
        }

        public static void ReleaseOwnedKdsReplyFile(string zipPath)
        {
            if (String.IsNullOrWhiteSpace(zipPath)) return;
            try {
                string fullZip = Path.GetFullPath(zipPath);
                string ownedDir = null;
                lock (kdsStageGate) {
                    kdsStagedFiles.TryGetValue(fullZip, out ownedDir);
                    kdsStagedFiles.Remove(fullZip);
                }
                if (String.IsNullOrEmpty(ownedDir)) return;
                EnsureNoReparseAncestors(ownedDir);
                OwnedFiles.CheckPath(ownedDir, fullZip);
                if (File.Exists(fullZip)) {
                    try {
                        File.Delete(fullZip);
                    }
                    catch (IOException) {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                        if (File.Exists(fullZip)) File.Delete(fullZip);
                    }
                }
                if (Directory.Exists(ownedDir) && Directory.GetFileSystemEntries(ownedDir).Length == 0)
                    Directory.Delete(ownedDir, false);
            }
            catch (Exception) { }
        }

        public static void ReceiveHddCardFsc(object logic, int resourceType, object selectedCard)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            ExecuteHddCardFsc(logic, resourceType, selectedCard, watchDir, new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, CancellationToken.None);
                });
        }

        internal static void ExecuteHddCardFsc(object logic, int resourceType, object selectedCard,
            string watchDirectory, CaptureStore store, CaptureHandler capture)
        {
            if (selectedCard == null) return;
            try {
                string vin = ReadVinFromLogic(logic);
                if (String.IsNullOrWhiteSpace(vin)) return;
                string appNr = (ReadMemberValue(selectedCard, "AppNr") as string ?? string.Empty).Trim();
                string uiNew = (ReadMemberValue(selectedCard, "UiNew") as string ?? string.Empty).Trim();
                if (String.IsNullOrWhiteSpace(appNr)) return;

                AuthRequest request = BuildSingleFscRequest(vin, appNr, uiNew, "HddDownloadFsc", true);
                if (request == null) return;

                FscImportReplyItem matched = TryCollectSingleFscFromBag(vin, request, appNr, uiNew);
                if (matched == null) {
                    matched = TryCollectSingleFscFromDirectory(watchDirectory, request, appNr, uiNew);
                }
                if (matched != null) {
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin, "HddNavFsc");
                } else {
                    Action verify = delegate {
                        request.Verify();
                        string currentVin = ReadVinFromLogic(logic);
                        if (!String.Equals(request.Vin, currentVin, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    };
                    verify();
                    CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                        verify();
                        return new PreparedReply { FscItems = ReplyAdapter.ParseFscImport(request, text) };
                    }, capture);
                    try {
                        verify();
                        matched = SelectHighestUpgradeCandidate(outcome.Reply != null ? outcome.Reply.FscItems : null, appNr, uiNew);
                        if (matched == null) throw new InvalidOperationException(Strings.Get("ErrFscMismatch"));
                        DiscardQuietly(store, request, outcome.SessionDirectory);
                    }
                    catch {
                        store.Discard(request, outcome.SessionDirectory);
                        throw;
                    }
                }

                if (resourceType == 0)
                    WriteMemberValue(selectedCard, "UiOfFreeOnlineFsc", matched.UpgradeIndexHex);
                else
                    WriteMemberValue(selectedCard, "UiOfPayOnlineFsc", matched.UpgradeIndexHex);
                if (matched.FscBytes != null && matched.FscBytes.Length > 0)
                    WriteMemberValue(selectedCard, "Fsc", matched.FscBytes);
                if (matched.CertBytes != null && matched.CertBytes.Length > 0)
                    WriteMemberValue(selectedCard, "FscCert", matched.CertBytes);
            }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { }
            catch (Exception) { }
        }

        public static object CollectHddNavFscFromWatch(object logic, string svin, Type ifscProvidedType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteCollectHddNavFscFromWatch(logic, svin, ifscProvidedType, watchDir);
        }

        internal static object ExecuteCollectHddNavFscFromWatch(object logic, string svin, Type ifscProvidedType, string watchDirectory)
        {
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            string vin17 = ReadVinFromLogic(logic);
            string effectiveVin = !String.IsNullOrWhiteSpace(svin) ? svin.Trim() : vin17;
            if (String.IsNullOrWhiteSpace(effectiveVin))
                return resultList;

            if (VehicleBagStore.IsValidVin17(vin17)) {
                FscImportReplyItem[] bagItems = CollectAllMatchingFscsFromFileSet(VehicleBagStore.ListBagFiles(vin17), effectiveVin, null, true);
                if (bagItems.Length > 0) {
                    AppendHydratedFscItems(resultList, bagItems, ifscProvidedType);
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "HddNavFsc");
                    return resultList;
                }
            }

            if (String.IsNullOrWhiteSpace(watchDirectory) || !Directory.Exists(watchDirectory))
                return resultList;

            try {
                EnsureNoReparseAncestors(watchDirectory);
                DirectoryInfo di = new DirectoryInfo(watchDirectory);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                    return resultList;
            }
            catch (Exception) {
                return resultList;
            }

            FscImportReplyItem[] items = CollectAllMatchingFscsFromDirectory(watchDirectory, effectiveVin, null, true);
            AppendHydratedFscItems(resultList, items, ifscProvidedType);
            if (items != null && items.Length > 0) {
                WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "HddNavFsc");
            }
            return resultList;
        }

        public static object ReceiveVehicleOrderDto(object session, Type dtoType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteVehicleOrderDto(session, dtoType, watchDir, new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static object ExecuteVehicleOrderDto(object session, Type dtoType, string watchDirectory, CaptureStore store, CaptureHandler capture)
        {
            if (dtoType == null) return null;
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();
                string vin17 = SessionVin(session).Trim().ToUpperInvariant();

                OfflineVehicleOrderData vo;
                BlankRescueProfile rescue;
                if (TryFindVehicleOrderFromBag(vin17, out vo, out rescue)) {
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "VehicleOrder");
                    return HydrateVehicleStateLayerDto(dtoType, vin17, vo, rescue);
                }

                if (TryFindVehicleOrderFromDirectory(watchDirectory, vin17, out vo, out rescue)) {
                    if (rescue == null) rescue = TryFindBlankRescueFromBag(vin17);
                    WorkbenchRuntimeStatus.RecordAutoFeed(vin17, "VehicleOrder");
                    return HydrateVehicleStateLayerDto(dtoType, vin17, vo, rescue);
                }

                string requestJson = "{\"vin17\":\"" + EscapeJsonText(vin17) + "\",\"flow\":\"VehicleOrder\"}";
                AuthRequest request = AuthRequest.FromVehicleOrder(requestJson, vin17);
                if (request == null) return null;

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    BlankRescueProfile pairedRescue;
                    OfflineVehicleOrderData parsedVo = ReplyAdapter.ParseVehicleOrder(request, text, out pairedRescue);
                    return new PreparedReply { VehicleOrderData = parsedVo, BlankRescueData = pairedRescue };
                }, capture);

                try {
                    verify();
                    if (outcome.Reply == null || outcome.Reply.VehicleOrderData == null)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    BlankRescueProfile effectiveRescue = outcome.Reply.BlankRescueData ?? TryFindBlankRescueFromBag(vin17);
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    return HydrateVehicleStateLayerDto(dtoType, vin17, outcome.Reply.VehicleOrderData, effectiveRescue);
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException) { return null; }
            catch (TimeoutException) { return null; }
            catch (Exception) { return null; }
        }

        public static object ReceiveZgwRescueDto(object vehicle, Type dtoType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteZgwRescueDto(vehicle, dtoType, watchDir, new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, CancellationToken.None);
                });
        }

        internal static string NormalizeAssignedVehicleVin(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return String.Empty;
            string norm = raw.Trim().ToUpperInvariant();
            if (!BlankRescueProfile.IsValidVin17(norm)) return String.Empty;
            bool allSame = true;
            for (int i = 1; i < norm.Length; i++) {
                if (norm[i] != norm[0]) {
                    allSame = false;
                    break;
                }
            }
            return allSame ? String.Empty : norm;
        }

        internal static object ExecuteZgwRescueDto(object vehicle, Type dtoType, string watchDirectory, CaptureStore store, CaptureHandler capture)
        {
            if (dtoType == null) return null;
            try {
                string effectiveVin = NormalizeAssignedVehicleVin(ReadVinFromVehicle(vehicle));

                if (!String.IsNullOrEmpty(effectiveVin)) {
                    BlankRescueProfile profile = TryFindBlankRescueFromBag(effectiveVin);
                    if (profile != null) {
                        WorkbenchRuntimeStatus.RecordAutoFeed(effectiveVin, "BlankGatewayRescue");
                        return HydrateVehicleStateLayerDto(dtoType, effectiveVin, TryParseEmbeddedVo(profile), profile);
                    }

                    profile = TryFindBlankRescueFromDirectory(watchDirectory, effectiveVin);
                    if (profile != null) {
                        WorkbenchRuntimeStatus.RecordAutoFeed(effectiveVin, "BlankGatewayRescue");
                        return HydrateVehicleStateLayerDto(dtoType, effectiveVin, TryParseEmbeddedVo(profile), profile);
                    }
                }

                string requestJson = "{\"vin17\":\"" + EscapeJsonText(effectiveVin) + "\",\"flow\":\"BlankGatewayRescue\"}";
                AuthRequest request = AuthRequest.FromBlankRescue(requestJson, effectiveVin);
                if (request == null) return null;

                Action<string> verifyWithCaptured = delegate(string capturedVin) {
                    request.Verify();
                    string currentVin = NormalizeAssignedVehicleVin(ReadVinFromVehicle(vehicle));
                    if (!String.IsNullOrEmpty(request.Vin)) {
                        if (!String.Equals(request.Vin, currentVin, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    } else if (!String.IsNullOrEmpty(currentVin)) {
                        if (String.IsNullOrEmpty(capturedVin) || !String.Equals(currentVin, capturedVin, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    }
                };
                verifyWithCaptured(null);

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verifyWithCaptured(null);
                    BlankRescueProfile parsed = ReplyAdapter.ParseBlankRescue(request, text);
                    verifyWithCaptured(parsed.Vin17);
                    return new PreparedReply { BlankRescueData = parsed };
                }, capture);

                try {
                    if (outcome.Reply == null || outcome.Reply.BlankRescueData == null)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    BlankRescueProfile captured = outcome.Reply.BlankRescueData;
                    verifyWithCaptured(captured.Vin17);
                    try { VehicleBagStore.TrySaveVerifiedReply(captured.Vin17, "BlankGatewayRescue", captured.ToJson()); }
                    catch (Exception) { }
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    return HydrateVehicleStateLayerDto(dtoType, captured.Vin17, TryParseEmbeddedVo(captured), captured);
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException) { return null; }
            catch (TimeoutException) { return null; }
            catch (Exception) { return null; }
        }

        public static string ResolveRescueBuildILevel(object vehicle, string configuredBuildILevel)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return ExecuteResolveRescueBuildILevel(vehicle, configuredBuildILevel, watchDir);
        }

        internal static string ExecuteResolveRescueBuildILevel(object vehicle, string configuredBuildILevel, string watchDirectory)
        {
            if (!String.IsNullOrWhiteSpace(configuredBuildILevel)) return configuredBuildILevel;
            try {
                string vin17 = NormalizeAssignedVehicleVin(ReadVinFromVehicle(vehicle));
                if (String.IsNullOrEmpty(vin17)) return configuredBuildILevel;
                BlankRescueProfile profile = TryFindBlankRescueFromBag(vin17);
                if (profile == null) {
                    profile = TryFindBlankRescueFromDirectory(watchDirectory, vin17);
                }
                if (profile != null && BlankRescueProfile.IsValidILevel(profile.BuildILevel)) {
                    return profile.BuildILevel;
                }
            }
            catch (Exception) { }
            return configuredBuildILevel;
        }

        private static string ReadVinFromVehicle(object vehicle)
        {
            if (vehicle == null) return String.Empty;
            string vin;
            if (NativeResultReader.TryReadString(vehicle, "VIN17", out vin) && !String.IsNullOrWhiteSpace(vin))
                return vin.Trim().ToUpperInvariant();
            if (NativeResultReader.TryReadString(vehicle, "VIN", out vin) && !String.IsNullOrWhiteSpace(vin))
                return vin.Trim().ToUpperInvariant();
            return String.Empty;
        }

        private static OfflineVehicleOrderData TryParseEmbeddedVo(BlankRescueProfile profile)
        {
            if (profile == null || String.IsNullOrWhiteSpace(profile.FaXml)) return null;
            OfflineVehicleOrderData vo;
            string errCode;
            string errMsg;
            return OfflineVehicleOrderParser.TryParseXml(profile.FaXml, out vo, out errCode, out errMsg) ? vo : null;
        }

        private static bool TryFindVehicleOrderFromBag(string vin17, out OfflineVehicleOrderData vo, out BlankRescueProfile rescue)
        {
            vo = null;
            rescue = null;
            if (!VehicleBagStore.IsValidVin17(vin17)) return false;
            string[] files = VehicleBagStore.ListBagFiles(vin17);
            if (files == null || files.Length == 0) return false;
            return TryScanFilesForVehicleOrder(files, vin17, true, out vo, out rescue);
        }

        private static bool TryFindVehicleOrderFromDirectory(string directory, string vin17, out OfflineVehicleOrderData vo, out BlankRescueProfile rescue)
        {
            vo = null;
            rescue = null;
            string[] files = ListSafeDirectoryFiles(directory);
            if (files.Length == 0) return false;
            return TryScanFilesForVehicleOrder(files, vin17, false, out vo, out rescue);
        }

        private static BlankRescueProfile TryFindBlankRescueFromBag(string vin17)
        {
            if (!VehicleBagStore.IsValidVin17(vin17)) return null;
            string[] files = VehicleBagStore.ListBagFiles(vin17);
            if (files == null || files.Length == 0) return null;
            return TryScanFilesForBlankRescue(files, vin17);
        }

        private static BlankRescueProfile TryFindBlankRescueFromDirectory(string directory, string vin17)
        {
            string[] files = ListSafeDirectoryFiles(directory);
            if (files.Length == 0) return null;
            return TryScanFilesForBlankRescue(files, vin17);
        }

        internal static string[] ListSafeDirectoryFiles(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) return new string[0];
            string trimmed = directory.Trim();
            if (trimmed.StartsWith("\\\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
                return new string[0];
            try {
                string fullPath = Path.GetFullPath(trimmed);
                if (fullPath.StartsWith("\\\\", StringComparison.Ordinal) || fullPath.StartsWith("//", StringComparison.Ordinal))
                    return new string[0];
                string root = Path.GetPathRoot(fullPath);
                if (String.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal))
                    return new string[0];
                DriveInfo drive = new DriveInfo(root);
                if (drive.DriveType == DriveType.Network) return new string[0];
                if (!Directory.Exists(fullPath)) return new string[0];
                EnsureNoReparseAncestors(fullPath);
                DirectoryInfo di = new DirectoryInfo(fullPath);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0) return new string[0];
                return Directory.GetFiles(fullPath);
            }
            catch (Exception) {
                return new string[0];
            }
        }

        private static List<string> OrderCandidateFilesNewestFirst(string[] rawFiles)
        {
            List<KeyValuePair<string, DateTime>> entries = new List<KeyValuePair<string, DateTime>>(rawFiles.Length);
            for (int i = 0; i < rawFiles.Length; i++) {
                try {
                    FileInfo fi = new FileInfo(rawFiles[i]);
                    if (!fi.Exists || fi.Length <= 0 || fi.Length > BlankRescueProfile.MaxProfileBytes || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                        continue;
                    entries.Add(new KeyValuePair<string, DateTime>(fi.FullName, fi.LastWriteTimeUtc));
                }
                catch (Exception) { }
            }
            entries.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b) {
                int cmp = b.Value.CompareTo(a.Value);
                if (cmp != 0) return cmp;
                return String.Compare(Path.GetFileName(a.Key), Path.GetFileName(b.Key), StringComparison.OrdinalIgnoreCase);
            });
            List<string> ordered = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++) ordered.Add(entries[i].Key);
            return ordered;
        }

        private static bool TryScanFilesForVehicleOrder(string[] rawFiles, string vin17, bool allowVinlessXml, out OfflineVehicleOrderData vo, out BlankRescueProfile rescue)
        {
            vo = null;
            rescue = null;
            List<string> ordered = OrderCandidateFilesNewestFirst(rawFiles);
            OfflineVehicleOrderData rescueEmbeddedVo = null;
            BlankRescueProfile foundRescue = null;
            int scanned = 0;
            for (int i = 0; i < ordered.Count && scanned < 128; i++) {
                string path = ordered[i];
                string ext = Path.GetExtension(path);
                bool isXml = String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase);
                bool isJson = String.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase);
                if (!isXml && !isJson) continue;
                scanned++;
                string text;
                if (!TryReadBoundedText(path, BlankRescueProfile.MaxProfileBytes, isXml, out text)) continue;
                if (isXml && vo == null) {
                    string rootName;
                    if (!OfflineVehicleOrderParser.IsVehicleOrderXmlRoot(text, out rootName)) continue;
                    OfflineVehicleOrderData candidate;
                    string errCode;
                    string errMsg;
                    if (!OfflineVehicleOrderParser.TryParseXml(text, out candidate, out errCode, out errMsg)) continue;
                    if (!String.IsNullOrEmpty(candidate.Vin17)) {
                        if (!String.Equals(candidate.Vin17, vin17, StringComparison.OrdinalIgnoreCase)) continue;
                    } else if (!allowVinlessXml) {
                        continue;
                    }
                    vo = candidate;
                } else if (isJson && foundRescue == null) {
                    BlankRescueProfile candidateRescue;
                    string errCode;
                    string errMsg;
                    if (!BlankRescueProfile.TryParse(text, out candidateRescue, out errCode, out errMsg)) continue;
                    if (!String.Equals(candidateRescue.Vin17, vin17, StringComparison.OrdinalIgnoreCase)) continue;
                    foundRescue = candidateRescue;
                    if (rescueEmbeddedVo == null) {
                        rescueEmbeddedVo = TryParseEmbeddedVo(candidateRescue);
                    }
                }
                if (vo != null && foundRescue != null) break;
            }
            if (vo == null) vo = rescueEmbeddedVo;
            rescue = foundRescue;
            return vo != null;
        }

        private static BlankRescueProfile TryScanFilesForBlankRescue(string[] rawFiles, string vin17)
        {
            List<string> ordered = OrderCandidateFilesNewestFirst(rawFiles);
            int scanned = 0;
            for (int i = 0; i < ordered.Count && scanned < 128; i++) {
                string path = ordered[i];
                if (!String.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) continue;
                scanned++;
                string text;
                if (!TryReadBoundedText(path, BlankRescueProfile.MaxProfileBytes, false, out text)) continue;
                BlankRescueProfile candidate;
                string errCode;
                string errMsg;
                if (!BlankRescueProfile.TryParse(text, out candidate, out errCode, out errMsg)) continue;
                if (!String.Equals(candidate.Vin17, vin17, StringComparison.OrdinalIgnoreCase)) continue;
                return candidate;
            }
            return null;
        }

        private static bool TryReadBoundedText(string path, int maxBytes, bool allowXmlFallback, out string text)
        {
            text = null;
            try {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length <= 0 || fi.Length > maxBytes || (fi.Attributes & FileAttributes.ReparsePoint) != 0)
                    return false;
                byte[] bytes = File.ReadAllBytes(fi.FullName);
                if (allowXmlFallback) {
                    if (!OfflineVehicleOrderParser.TryDecodeXmlBytes(bytes, out text)) return false;
                    return !String.IsNullOrWhiteSpace(text);
                }
                using (MemoryStream ms = new MemoryStream(bytes, false))
                using (StreamReader sr = new StreamReader(ms, new UTF8Encoding(false, true), true)) {
                    text = sr.ReadToEnd();
                }
                return !String.IsNullOrWhiteSpace(text);
            }
            catch (Exception) {
                return false;
            }
        }

        internal static object HydrateVehicleStateLayerDto(Type dtoType, string vin17, OfflineVehicleOrderData vo, BlankRescueProfile rescue)
        {
            if (dtoType == null) return null;
            object dto = Activator.CreateInstance(dtoType);
            WriteMemberValue(dto, "Vin", vin17 ?? String.Empty);
            WriteMemberValue(dto, "LastUpdateDate", DateTime.UtcNow);

            string series = vo != null ? vo.Series : (rescue != null ? rescue.Series : String.Empty);
            string typeKey = vo != null ? vo.TypeKey : (rescue != null ? rescue.TypeKey : String.Empty);

            PropertyInfo modelKeyProp = dtoType.GetProperty("ModelKeyInformation", BindingFlags.Instance | BindingFlags.Public);
            if (modelKeyProp != null && modelKeyProp.CanWrite && (!String.IsNullOrEmpty(series) || !String.IsNullOrEmpty(typeKey))) {
                object modelKeyObj = Activator.CreateInstance(modelKeyProp.PropertyType);
                WriteMemberValue(modelKeyObj, "ESeries", series);
                WriteMemberValue(modelKeyObj, "BaseModelKey", typeKey);
                WriteMemberValue(modelKeyObj, "ModelKey", typeKey);
                modelKeyProp.SetValue(dto, modelKeyObj, null);
            }

            if (rescue != null && !String.IsNullOrEmpty(rescue.BuildILevel)) {
                PropertyInfo baseDataProp = dtoType.GetProperty("BaseData", BindingFlags.Instance | BindingFlags.Public);
                if (baseDataProp != null && baseDataProp.CanWrite) {
                    object baseDataObj = Activator.CreateInstance(baseDataProp.PropertyType);
                    PropertyInfo iLevelProp = baseDataProp.PropertyType.GetProperty("ILevel", BindingFlags.Instance | BindingFlags.Public);
                    if (iLevelProp != null && iLevelProp.CanWrite) {
                        object iLevelObj = Activator.CreateInstance(iLevelProp.PropertyType);
                        WriteMemberValue(iLevelObj, "ILevelExworks", rescue.BuildILevel);
                        WriteMemberValue(iLevelObj, "ILevel", String.IsNullOrEmpty(rescue.TargetILevel) ? rescue.BuildILevel : rescue.TargetILevel);
                        WriteMemberValue(iLevelObj, "Source", "OFFLINE_RESCUE");
                        iLevelProp.SetValue(baseDataObj, iLevelObj, null);
                    }
                    baseDataProp.SetValue(dto, baseDataObj, null);
                }
            }

            PropertyInfo seDataProp = dtoType.GetProperty("SpecialEquipmentData", BindingFlags.Instance | BindingFlags.Public);
            if (vo != null && seDataProp != null && seDataProp.CanWrite) {
                object seDataObj = Activator.CreateInstance(seDataProp.PropertyType);
                PropertyInfo seListProp = seDataProp.PropertyType.GetProperty("SpecialEquipments", BindingFlags.Instance | BindingFlags.Public);
                if (seListProp != null && seListProp.CanWrite && seListProp.PropertyType.IsGenericType) {
                    Type itemType = seListProp.PropertyType.GetGenericArguments()[0];
                    System.Collections.IList seList = (System.Collections.IList)Activator.CreateInstance(seListProp.PropertyType);
                    for (int i = 0; i < vo.Options.Count; i++) {
                        string sa = vo.Options[i];
                        string saCode = sa.Length == 3 ? ("0" + sa) : (sa.StartsWith("0", StringComparison.Ordinal) ? sa : ("0" + sa));
                        seList.Add(CreateSpecialEquipmentDto(itemType, "S", saCode));
                    }
                    for (int i = 0; i < vo.EWords.Count; i++) {
                        seList.Add(CreateSpecialEquipmentDto(itemType, "E", vo.EWords[i]));
                    }
                    for (int i = 0; i < vo.HoWords.Count; i++) {
                        seList.Add(CreateSpecialEquipmentDto(itemType, "H", vo.HoWords[i]));
                    }
                    if (!String.IsNullOrEmpty(vo.Zeitkriterium)) {
                        seList.Add(CreateSpecialEquipmentDto(itemType, "F", vo.Zeitkriterium));
                    }
                    if (!String.IsNullOrEmpty(vo.PaintCode)) {
                        seList.Add(CreateSpecialEquipmentDto(itemType, "L", vo.PaintCode));
                    }
                    if (!String.IsNullOrEmpty(vo.Upholstery)) {
                        seList.Add(CreateSpecialEquipmentDto(itemType, "P", vo.Upholstery));
                    }
                    seListProp.SetValue(seDataObj, seList, null);
                }
                seDataProp.SetValue(dto, seDataObj, null);
            }

            PropertyInfo ecuDataProp = dtoType.GetProperty("EcuData", BindingFlags.Instance | BindingFlags.Public);
            if (ecuDataProp != null && ecuDataProp.CanWrite) {
                object ecuDataObj = Activator.CreateInstance(ecuDataProp.PropertyType);
                PropertyInfo ecusProp = ecuDataProp.PropertyType.GetProperty("Ecus", BindingFlags.Instance | BindingFlags.Public);
                if (ecusProp != null && ecusProp.CanWrite && ecusProp.PropertyType.IsGenericType) {
                    Type ecuDtoType = ecusProp.PropertyType.GetGenericArguments()[0];
                    System.Collections.IList ecuList = (System.Collections.IList)Activator.CreateInstance(ecusProp.PropertyType);
                    if (rescue != null) {
                        IList<int> addrs = rescue.ResolveEffectiveEcuAddresses();
                        IDictionary<int, IList<string>> svkMap = rescue.ResolveEffectiveSvkMap();
                        IDictionary<int, string> variants = rescue.ResolveEffectiveEcuVariants();
                        PropertyInfo svksProp = ecuDtoType.GetProperty("Svks", BindingFlags.Instance | BindingFlags.Public);
                        Type svkDtoType = svksProp != null && svksProp.PropertyType.IsGenericType ? svksProp.PropertyType.GetGenericArguments()[0] : null;
                        for (int i = 0; i < addrs.Count; i++) {
                            int addr = addrs[i];
                            object ecuObj = Activator.CreateInstance(ecuDtoType);
                            WriteMemberValue(ecuObj, "EcuAddressDecimal", addr.ToString(CultureInfo.InvariantCulture));
                            string variant;
                            if (variants.TryGetValue(addr, out variant) && !String.IsNullOrEmpty(variant)) {
                                WriteMemberValue(ecuObj, "SgbdVar", variant);
                            }
                            WriteMemberValue(ecuObj, "InstalledCurrent", true);
                            WriteMemberValue(ecuObj, "InstalledDOM", true);
                            IList<string> sgbms;
                            if (svksProp != null && svkDtoType != null && svkMap.TryGetValue(addr, out sgbms) && sgbms != null && sgbms.Count > 0) {
                                System.Collections.IList svkList = (System.Collections.IList)Activator.CreateInstance(svksProp.PropertyType);
                                for (int j = 0; j < sgbms.Count; j++) {
                                    string[] parts = sgbms[j].Split('-');
                                    if (parts.Length != 3) continue;
                                    object svkObj = Activator.CreateInstance(svkDtoType);
                                    WriteMemberValue(svkObj, "ProcessClassName", parts[0]);
                                    WriteMemberValue(svkObj, "SgbmIdentifier", parts[1]);
                                    WriteMemberValue(svkObj, "Version", parts[2]);
                                    svkList.Add(svkObj);
                                }
                                if (svkList.Count > 0) {
                                    svksProp.SetValue(ecuObj, svkList, null);
                                    WriteMemberValue(ecuObj, "AmountOfSVKs", svkList.Count);
                                }
                            }
                            ecuList.Add(ecuObj);
                        }
                    }
                    ecusProp.SetValue(ecuDataObj, ecuList, null);
                }
                ecuDataProp.SetValue(dto, ecuDataObj, null);
            }

            return dto;
        }

        private static object CreateSpecialEquipmentDto(Type itemType, string category, string code)
        {
            object item = Activator.CreateInstance(itemType);
            WriteMemberValue(item, "Category", category);
            WriteMemberValue(item, "Code", code);
            WriteMemberValue(item, "InstalledCurrent", true);
            WriteMemberValue(item, "InstalledDOM", false);
            return item;
        }

        private static string ReadVinFromLogic(object logic)
        {
            if (logic == null) return string.Empty;
            object vec = ReadMemberValue(logic, "VecInfo");
            if (vec == null) return string.Empty;
            string vin17 = ReadMemberValue(vec, "VIN17") as string;
            if (!String.IsNullOrWhiteSpace(vin17)) return vin17.Trim().ToUpperInvariant();
            string vin7 = ReadMemberValue(vec, "VIN7") as string;
            return !String.IsNullOrWhiteSpace(vin7) ? vin7.Trim().ToUpperInvariant() : string.Empty;
        }

        private static AuthRequest BuildSingleFscRequest(string vin, string appNo, string upgradeIndex, string flow, bool requireCert)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"vin\":\"").Append(EscapeJsonText(vin ?? string.Empty)).Append('"');
            if (!String.IsNullOrEmpty(flow))
                sb.Append(",\"flow\":\"").Append(EscapeJsonText(flow)).Append('"');
            sb.Append(",\"needed\":[");
            if (!String.IsNullOrWhiteSpace(appNo)) {
                string cleanApp = NormalizeHexInput(appNo);
                string cleanUpg = String.IsNullOrWhiteSpace(upgradeIndex) ? string.Empty : NormalizeHexInput(upgradeIndex);
                sb.Append("{\"appNo\":\"").Append(EscapeJsonText(cleanApp)).Append("\",\"upgradeIndex\":\"").Append(EscapeJsonText(cleanUpg)).Append('"');
                if (requireCert) sb.Append(",\"requireCert\":true");
                sb.Append('}');
            }
            sb.Append("]}");
            return AuthRequest.FromFscRequest(sb.ToString(), vin);
        }

        private static string NormalizeHexInput(string raw)
        {
            string s = (raw ?? string.Empty).Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int val;
            if (int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val) && val >= 0 && val <= 0xFFFF)
                return val.ToString("X4", CultureInfo.InvariantCulture);
            return s;
        }

        private static FscImportReplyItem ObtainSingleFscItem(object session, string applicationNo, string upgradeIndex, string flow,
            string watchDirectory, CaptureStore store, CaptureHandler capture, CancellationToken cancellation)
        {
            string vin17 = SessionVin(session);
            AuthRequest request = BuildSingleFscRequest(vin17, applicationNo, upgradeIndex, flow, false);
            if (request == null) return null;

            FscImportReplyItem bagMatch = TryCollectSingleFscFromBag(vin17, request, applicationNo, upgradeIndex);
            if (bagMatch != null) {
                WorkbenchRuntimeStatus.RecordAutoFeed(vin17, flow);
                return bagMatch;
            }

            FscImportReplyItem watchMatch = TryCollectSingleFscFromDirectory(watchDirectory, request, applicationNo, upgradeIndex);
            if (watchMatch != null) {
                WorkbenchRuntimeStatus.RecordAutoFeed(vin17, flow);
                return watchMatch;
            }

            Action verify = delegate {
                cancellation.ThrowIfCancellationRequested();
                request.Verify();
                if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
            };
            verify();

            CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                verify();
                return new PreparedReply { FscItems = ReplyAdapter.ParseFscImport(request, text) };
            }, capture);

            try {
                verify();
                FscImportReplyItem best = SelectHighestUpgradeCandidate(outcome.Reply != null ? outcome.Reply.FscItems : null, applicationNo, upgradeIndex);
                if (best == null) throw new InvalidOperationException(Strings.Get("ErrFscMismatch"));
                DiscardQuietly(store, request, outcome.SessionDirectory);
                return best;
            }
            catch {
                store.Discard(request, outcome.SessionDirectory);
                throw;
            }
        }

        private static FscImportReplyItem TryCollectSingleFscFromBag(string vin, AuthRequest request, string applicationNo, string upgradeIndex)
        {
            string[] bagFiles = VehicleBagStore.ListBagFiles(vin);
            if (bagFiles.Length == 0) return null;
            FscImportReplyItem[] candidates = CollectFscsMatchingRequestFromFileSet(bagFiles, request);
            return SelectHighestUpgradeCandidate(candidates, applicationNo, upgradeIndex);
        }

        private static System.Collections.IList CollectRepFscFromBagFiles(object fscImportService, object session, Type ifscProvidedType, string vin17)
        {
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            string[] bagFiles = VehicleBagStore.ListBagFiles(vin17);
            if (bagFiles.Length == 0) return resultList;

            if (fscImportService == null) {
                FscImportReplyItem[] items = CollectAllMatchingFscsFromFileSet(bagFiles, vin17, session, false);
                AppendHydratedFscItems(resultList, items, ifscProvidedType);
                return resultList;
            }

            string requestJson;
            string reqVin;
            System.Collections.Generic.Dictionary<string, string> neededDiagByKey;
            BuildFscRequestPayload(fscImportService, session, false, out requestJson, out reqVin, out neededDiagByKey);
            if (neededDiagByKey.Count == 0) return resultList;

            AuthRequest request = AuthRequest.FromFscRequest(requestJson, reqVin);
            if (request == null) return resultList;

            FscImportReplyItem[] raw = CollectFscsMatchingRequestFromFileSet(bagFiles, request);
            List<FscImportReplyItem> collected = new List<FscImportReplyItem>();
            HashSet<string> matchedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < raw.Length; k++) {
                string id = raw[k].ApplicationNoHex + raw[k].UpgradeIndexHex;
                if (!neededDiagByKey.ContainsKey(id) || !matchedKeys.Add(id)) continue;
                ApplyNeededDiagAddress(raw[k], neededDiagByKey[id]);
                collected.Add(raw[k]);
            }
            AppendHydratedFscItems(resultList, collected.ToArray(), ifscProvidedType);
            return resultList;
        }

        private static FscImportReplyItem[] CollectAllMatchingFscsFromFileSet(string[] files, string vin, object session, bool requireCert)
        {
            if (files == null || files.Length == 0) return new FscImportReplyItem[0];
            string payloadJson = requireCert
                ? ("{\"vin\":\"" + EscapeJsonText(vin ?? string.Empty) + "\",\"requireCert\":true}")
                : ("{\"vin\":\"" + EscapeJsonText(vin ?? string.Empty) + "\"}");
            AuthRequest request = AuthRequest.FromFscRequest(payloadJson, vin);
            if (request == null) return new FscImportReplyItem[0];
            FscImportReplyItem[] items = CollectFscsMatchingRequestFromFileSet(files, request);
            List<FscImportReplyItem> deduped = new List<FscImportReplyItem>();
            Dictionary<string, int> indexByKey = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Length; i++) {
                if (requireCert && (items[i].CertBytes == null || items[i].CertBytes.Length == 0)) continue;
                string key = items[i].ApplicationNoHex + items[i].UpgradeIndexHex;
                if (session != null && (String.IsNullOrEmpty(items[i].DiagnoseAddr) || String.Equals(items[i].DiagnoseAddr, "00", StringComparison.Ordinal))) {
                    string resolvedDiag = TryResolveSwtDiagAddr(null, session, items[i].ApplicationNumber, items[i].UpgradeIndex);
                    ApplyNeededDiagAddress(items[i], resolvedDiag);
                }
                int prevIdx;
                if (!indexByKey.TryGetValue(key, out prevIdx)) {
                    indexByKey[key] = deduped.Count;
                    deduped.Add(items[i]);
                } else if ((deduped[prevIdx].CertBytes == null || deduped[prevIdx].CertBytes.Length == 0)
                    && items[i].CertBytes != null && items[i].CertBytes.Length > 0) {
                    deduped[prevIdx] = items[i];
                }
            }
            return deduped.ToArray();
        }

        private static FscImportReplyItem[] CollectFscsMatchingRequestFromFileSet(string[] rawFiles, AuthRequest request)
        {
            List<FscImportReplyItem> collected = new List<FscImportReplyItem>();
            if (rawFiles == null || rawFiles.Length == 0) return collected.ToArray();
            List<KeyValuePair<string, DateTime>> ordered = new List<KeyValuePair<string, DateTime>>(rawFiles.Length);
            List<string> certFiles = new List<string>();
            for (int i = 0; i < rawFiles.Length; i++) {
                try {
                    FileInfo fi = new FileInfo(rawFiles[i]);
                    if (!fi.Exists || (fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    string ext = fi.Extension;
                    if (String.Equals(ext, ".der", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(ext, ".cer", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(ext, ".crt", StringComparison.OrdinalIgnoreCase)) {
                        certFiles.Add(fi.FullName);
                    }
                    ordered.Add(new KeyValuePair<string, DateTime>(fi.FullName, fi.LastWriteTimeUtc));
                }
                catch (Exception) { }
            }
            ordered.Sort(delegate(KeyValuePair<string, DateTime> a, KeyValuePair<string, DateTime> b) {
                int cmp = b.Value.CompareTo(a.Value);
                if (cmp != 0) return cmp;
                return String.Compare(Path.GetFileName(a.Key), Path.GetFileName(b.Key), StringComparison.OrdinalIgnoreCase);
            });

            int scannedFsc = 0;
            for (int i = 0; i < ordered.Count && scannedFsc < 256; i++) {
                string path = ordered[i].Key;
                string ext = Path.GetExtension(path);
                bool isRawFsc = String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase);
                if (!isRawFsc &&
                    !String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase) &&
                    !String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }
                scannedFsc++;
                try {
                    string[] loadInputs;
                    if (isRawFsc && certFiles.Count > 0) {
                        List<string> group = new List<string>(1 + certFiles.Count);
                        group.Add(path);
                        group.AddRange(certFiles);
                        loadInputs = group.ToArray();
                    } else {
                        loadInputs = new[] { path };
                    }
                    string[] payloads = ReplyFileLoader.LoadCandidatesForKind(loadInputs, "FscActivate");
                    for (int p = 0; p < payloads.Length; p++) {
                        try {
                            FscImportReplyItem[] items = ReplyAdapter.ParseFscImport(request, payloads[p]);
                            if (items != null && items.Length > 0) collected.AddRange(items);
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception) { }
            }
            return collected.ToArray();
        }

        private static FscImportReplyItem TryCollectSingleFscFromDirectory(string watchDirectory, AuthRequest request, string applicationNo, string upgradeIndex)
        {
            if (String.IsNullOrWhiteSpace(watchDirectory) || !Directory.Exists(watchDirectory))
                return null;
            try {
                EnsureNoReparseAncestors(watchDirectory);
                DirectoryInfo di = new DirectoryInfo(watchDirectory);
                if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                    return null;
            }
            catch (Exception) {
                return null;
            }
            FscImportReplyItem[] candidates = CollectFscsMatchingRequestFromDirectory(watchDirectory, request);
            return SelectHighestUpgradeCandidate(candidates, applicationNo, upgradeIndex);
        }

        private static FscImportReplyItem SelectHighestUpgradeCandidate(FscImportReplyItem[] items, string applicationNo, string minUpgradeIndex)
        {
            if (items == null || items.Length == 0) return null;
            int? reqApp = TryParseHexWordNullable(applicationNo);
            int minUi = TryParseHexWordNullable(minUpgradeIndex) ?? 0;
            FscImportReplyItem best = null;
            for (int i = 0; i < items.Length; i++) {
                FscImportReplyItem cur = items[i];
                if (cur == null) continue;
                if (reqApp.HasValue && cur.ApplicationNumber != reqApp.Value) continue;
                if (cur.UpgradeIndex < minUi) continue;
                if (best == null || cur.UpgradeIndex > best.UpgradeIndex) best = cur;
            }
            return best;
        }

        private static int? TryParseHexWordNullable(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            string s = raw.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s.Substring(2);
            int v;
            if (int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 0xFFFF)
                return v;
            return null;
        }

        private static FscImportReplyItem AlignApplicationNoForNative(FscImportReplyItem item, string requestedAppNo)
        {
            if (item == null || String.IsNullOrWhiteSpace(requestedAppNo)) return item;
            string req = requestedAppNo.Trim();
            int? reqNum = TryParseHexWordNullable(req);
            if (!reqNum.HasValue || reqNum.Value != item.ApplicationNumber || String.Equals(item.ApplicationNoHex, req, StringComparison.Ordinal))
                return item;
            return new FscImportReplyItem {
                ApplicationNoHex = req,
                UpgradeIndexHex = item.UpgradeIndexHex,
                ApplicationNumber = item.ApplicationNumber,
                UpgradeIndex = item.UpgradeIndex,
                VinShort = item.VinShort,
                VinFull = item.VinFull,
                DiagnoseAddr = item.DiagnoseAddr,
                FscBase64 = item.FscBase64,
                FscBytes = item.FscBytes,
                CertBase64 = item.CertBase64,
                CertBytes = item.CertBytes,
                SourceLabel = item.SourceLabel
            };
        }

        private static FscImportReplyItem[] CollectAllMatchingFscsFromDirectory(string watchDirectory, string vin, object session, bool requireCert)
        {
            string payloadJson = requireCert
                ? ("{\"vin\":\"" + EscapeJsonText(vin ?? string.Empty) + "\",\"requireCert\":true}")
                : ("{\"vin\":\"" + EscapeJsonText(vin ?? string.Empty) + "\"}");
            AuthRequest request = AuthRequest.FromFscRequest(payloadJson, vin);
            if (request == null) return new FscImportReplyItem[0];
            FscImportReplyItem[] items = CollectFscsMatchingRequestFromDirectory(watchDirectory, request);
            System.Collections.Generic.List<FscImportReplyItem> deduped = new System.Collections.Generic.List<FscImportReplyItem>();
            System.Collections.Generic.Dictionary<string, int> indexByKey = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < items.Length; i++) {
                if (requireCert && (items[i].CertBytes == null || items[i].CertBytes.Length == 0)) continue;
                string key = items[i].ApplicationNoHex + items[i].UpgradeIndexHex;
                if (session != null && (String.IsNullOrEmpty(items[i].DiagnoseAddr) || String.Equals(items[i].DiagnoseAddr, "00", StringComparison.Ordinal))) {
                    string resolvedDiag = TryResolveSwtDiagAddr(null, session, items[i].ApplicationNumber, items[i].UpgradeIndex);
                    ApplyNeededDiagAddress(items[i], resolvedDiag);
                }
                int prevIdx;
                if (!indexByKey.TryGetValue(key, out prevIdx)) {
                    indexByKey[key] = deduped.Count;
                    deduped.Add(items[i]);
                } else if ((deduped[prevIdx].CertBytes == null || deduped[prevIdx].CertBytes.Length == 0)
                    && items[i].CertBytes != null && items[i].CertBytes.Length > 0) {
                    deduped[prevIdx] = items[i];
                }
            }
            return deduped.ToArray();
        }

        private static FscImportReplyItem[] CollectFscsMatchingRequestFromDirectory(string watchDirectory, AuthRequest request)
        {
            System.Collections.Generic.List<FscImportReplyItem> collected = new System.Collections.Generic.List<FscImportReplyItem>();
            string[] files = Directory.GetFiles(watchDirectory);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            int scannedFsc = 0;
            for (int i = 0; i < files.Length && scannedFsc < 256; i++) {
                string path = files[i];
                string ext = Path.GetExtension(path);
                if (!String.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(ext, ".fsc", StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
                    continue;
                scannedFsc++;
                try {
                    string[] payloads = ReplyFileLoader.LoadCandidatesForKind(new[] { path }, "FscActivate");
                    for (int p = 0; p < payloads.Length; p++) {
                        try {
                            FscImportReplyItem[] items = ReplyAdapter.ParseFscImport(request, payloads[p]);
                            if (items != null && items.Length > 0) collected.AddRange(items);
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception) { }
            }
            return collected.ToArray();
        }

        private static string StageKdsReplyZip(string stagingRoot, string vin17, byte[] cleanZip)
        {
            string rootFull = Path.GetFullPath(stagingRoot);
            EnsureNoReparseAncestors(rootFull);
            OwnedFiles.EnsureDirectory(rootFull, rootFull);
            string guid = Guid.NewGuid().ToString("N");
            string stageDir = Path.Combine(rootFull, guid);
            OwnedFiles.EnsureDirectory(rootFull, stageDir);

            StringBuilder vinSanitized = new StringBuilder();
            string sourceVin = vin17 ?? string.Empty;
            for (int i = 0; i < sourceVin.Length; i++) {
                char c = sourceVin[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                    vinSanitized.Append(char.ToUpperInvariant(c));
            }
            if (vinSanitized.Length == 0) vinSanitized.Append("UNKNOWNVIN");
            string fileName = "TokenRequest_" + vinSanitized.ToString() + "_" + guid + "_response.zip";
            string zipPath = Path.Combine(stageDir, fileName);
            OwnedFiles.CheckPath(stageDir, zipPath);
            using (FileStream fs = new FileStream(zipPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                fs.Write(cleanZip, 0, cleanZip.Length);
            lock (kdsStageGate) {
                kdsStagedFiles[Path.GetFullPath(zipPath)] = stageDir;
            }
            return zipPath;
        }

        public static object ReceiveNewFscViaAuth(object fscImportService, object session, Type ifscProvidedType)
        {
            return ExecuteNewFscViaAuth(fscImportService, session, ifscProvidedType,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static object ExecuteNewFscViaAuth(object fscImportService, object session, Type ifscProvidedType,
            CaptureStore store, CaptureHandler capture)
        {
            return ExecuteNewFscViaAuthCore(fscImportService, session, ifscProvidedType, true, store, capture);
        }

        private static object ExecuteNewFscViaAuthCore(object fscImportService, object session, Type ifscProvidedType,
            bool forceRequireCert, CaptureStore store, CaptureHandler capture)
        {
            ConsumeAbortFlag(fscAborts, session);
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            try {
                CancellationToken cancellation = SessionCancellation(session);
                cancellation.ThrowIfCancellationRequested();

                string requestJson;
                string vin17;
                System.Collections.Generic.Dictionary<string, string> neededDiagByKey;
                BuildFscRequestPayload(fscImportService, session, forceRequireCert, out requestJson, out vin17, out neededDiagByKey);
                if (neededDiagByKey.Count == 0)
                    return resultList;

                AuthRequest request = AuthRequest.FromFscRequest(requestJson, vin17);
                if (request == null) throw new InvalidOperationException(Strings.Get("ErrInvalidRequest"));

                Action verify = delegate {
                    cancellation.ThrowIfCancellationRequested();
                    request.Verify();
                    if (!String.Equals(request.Vin, SessionVin(session), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                };
                verify();

                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    verify();
                    return new PreparedReply { FscItems = ReplyAdapter.ParseFscImport(request, text) };
                }, capture);

                try {
                    verify();
                    if (outcome.Reply == null || outcome.Reply.FscItems == null || outcome.Reply.FscItems.Length == 0)
                        throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                    for (int i = 0; i < outcome.Reply.FscItems.Length; i++) {
                        string id = outcome.Reply.FscItems[i].ApplicationNoHex + outcome.Reply.FscItems[i].UpgradeIndexHex;
                        string diag;
                        if (neededDiagByKey.TryGetValue(id, out diag))
                            ApplyNeededDiagAddress(outcome.Reply.FscItems[i], diag);
                    }
                    AppendHydratedFscItems(resultList, outcome.Reply.FscItems, ifscProvidedType);
                    DiscardQuietly(store, request, outcome.SessionDirectory);
                    return resultList;
                }
                catch {
                    store.Discard(request, outcome.SessionDirectory);
                    throw;
                }
            }
            catch (OperationCanceledException) {
                RecordAbortFlag(fscAborts, session);
                return resultList;
            }
            catch (TimeoutException) {
                RecordAbortFlag(fscAborts, session);
                return resultList;
            }
            catch (Exception) {
                RecordAbortFlag(fscAborts, session);
                return resultList;
            }
        }

        public static bool HandleInteractiveFscImport(object fscImportManager, object fscImportService, object session, Type ifscProvidedType)
        {
            return ExecuteInteractiveFscImport(fscImportManager, fscImportService, session, ifscProvidedType,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) {
                    return Show(value, store, prepare, SessionCancellation(session));
                });
        }

        internal static bool ExecuteInteractiveFscImport(object fscImportManager, object fscImportService, object session, Type ifscProvidedType,
            CaptureStore store, CaptureHandler capture)
        {
            ConsumeAbortFlag(fscAborts, session);
            if (fscImportService == null || ifscProvidedType == null) {
                RecordAbortFlag(fscAborts, session);
                return false;
            }
            int remaining = CountMissingFsc(fscImportService);
            for (int round = 0; round < 16 && remaining > 0; round++) {
                object rawList = ExecuteNewFscViaAuthCore(fscImportService, session, ifscProvidedType, false, store, capture);
                System.Collections.IList list = rawList as System.Collections.IList;
                if (list == null || list.Count == 0) {
                    RecordAbortFlag(fscAborts, session);
                    return false;
                }

                InvokeEvaluateFscs(fscImportService, list, false);
                int nextRemaining = CountMissingFsc(fscImportService);
                if (nextRemaining <= 0) return true;
                if (nextRemaining >= remaining) break;
                remaining = nextRemaining;
            }

            if (CountMissingFsc(fscImportService) <= 0) return true;
            RecordAbortFlag(fscAborts, session);
            return false;
        }

        private static bool AnyMissingFsc(object fscImportService)
        {
            return CountMissingFsc(fscImportService) > 0;
        }

        private static int CountMissingFsc(object fscImportService)
        {
            System.Collections.IEnumerable swtCodes = ReadMemberValue(fscImportService, "swtCodes") as System.Collections.IEnumerable;
            if (swtCodes == null) swtCodes = ReadMemberValue(fscImportService, "SwtCodes") as System.Collections.IEnumerable;
            if (swtCodes == null) return 0;
            int count = 0;
            foreach (object code in swtCodes) {
                if (code == null) continue;
                if (ReadMemberValue(code, "Fsc") == null) count++;
            }
            return count;
        }

        private static void InvokeEvaluateFscs(object fscImportService, object list, bool isRepFsc)
        {
            MethodInfo method = fscImportService.GetType().GetMethod("EvaluateFscs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) throw new MissingMethodException("FscImportService.EvaluateFscs");
            method.Invoke(fscImportService, new object[] { list, isRepFsc });
        }

        private static object HydrateSecureCodingResponse(SecureCodingReplyPayload payload, Type responseType)
        {
            if (payload == null || responseType == null)
                throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));

            Assembly progAsm = responseType.Assembly;
            if (!payload.IsPrecomputedZip) {
                Type jsonHelperType = FindTypeInDomain(progAsm, "BMW.Rheingold.Programming.Controller.SecureCoding.Helper.JsonHelper");
                if (jsonHelperType == null) throw new TypeLoadException("JsonHelper");
                MethodInfo readMethod = jsonHelperType.GetMethod("ReadResponseJson", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
                if (readMethod == null) readMethod = jsonHelperType.GetMethod("ReadResponseJson", BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                object instance = readMethod != null && !readMethod.IsStatic ? Activator.CreateInstance(jsonHelperType) : null;
                object parsed = readMethod != null ? readMethod.Invoke(instance, new object[] { payload.ResponseJsonText }) : null;
                if (parsed == null) throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                return parsed;
            }

            string targetDir = ResolveSecureCodingDirectory(progAsm, payload.Vin17);
            WriteNcdFilesSafely(targetDir, payload.NcdFiles);

            object responseObj = Activator.CreateInstance(responseType);
            WriteMemberValue(responseObj, "vin17", payload.Vin17);
            FieldInfo statusField = responseType.GetField("status", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (statusField != null) {
                object stObj = Activator.CreateInstance(statusField.FieldType);
                WriteMemberValue(stObj, "code", "0200");
                WriteMemberValue(stObj, "errorMessage", string.Empty);
                WriteMemberValue(stObj, "appErrorId", string.Empty);
                statusField.SetValue(responseObj, stObj);
            }
            FieldInfo signedField = responseType.GetField("signedNcd", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (signedField != null && signedField.FieldType.IsArray) {
                object emptyArr = Array.CreateInstance(signedField.FieldType.GetElementType(), 0);
                signedField.SetValue(responseObj, emptyArr);
            }
            if (!String.IsNullOrEmpty(payload.FpBase64))
                WriteMemberValue(responseObj, "fp", payload.FpBase64);
            if (!String.IsNullOrEmpty(payload.VpcResponse))
                WriteMemberValue(responseObj, "vpcResponse", payload.VpcResponse);
            return responseObj;
        }

        private static string ResolveSecureCodingDirectory(Assembly progAsm, string vin17)
        {
            Type cfgType = FindTypeInDomain(progAsm, "BMW.Rheingold.Programming.Data.SecureCodingConfigWrapper");
            if (cfgType == null) throw new TypeLoadException("SecureCodingConfigWrapper");
            MethodInfo m = cfgType.GetMethod("GetSecureCodingPathWithVin", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (m == null) throw new MissingMethodException("GetSecureCodingPathWithVin");
            string dir = m.Invoke(null, new object[] { vin17 }) as string;
            if (String.IsNullOrWhiteSpace(dir)) throw new InvalidOperationException("Empty NCD output directory.");
            return dir;
        }

        private static void WriteNcdFilesSafely(string targetDirectory, System.Collections.Generic.Dictionary<string, byte[]> files)
        {
            if (files == null || files.Count == 0) throw new InvalidOperationException(Strings.Get("ErrZipNoNcd"));
            EnsureNoReparseAncestors(targetDirectory);
            Directory.CreateDirectory(targetDirectory);
            DirectoryInfo dirInfo = new DirectoryInfo(targetDirectory);
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Untrusted NCD target directory.");

            string fullRoot = Path.GetFullPath(targetDirectory);
            if (!fullRoot.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                fullRoot += Path.DirectorySeparatorChar;

            foreach (System.Collections.Generic.KeyValuePair<string, byte[]> entry in files) {
                string fileName = Path.GetFileName(entry.Key);
                if (String.IsNullOrWhiteSpace(fileName) || fileName.Contains(".."))
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                string destPath = Path.GetFullPath(Path.Combine(fullRoot, fileName));
                if (!destPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrReplyFormat"));
                if (File.Exists(destPath)) {
                    FileInfo fi = new FileInfo(destPath);
                    if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Untrusted existing NCD file.");
                }
                File.WriteAllBytes(destPath, entry.Value);
            }
        }

        private static void EnsureNoReparseAncestors(string directoryPath)
        {
            string current = Path.GetFullPath(directoryPath);
            while (!String.IsNullOrEmpty(current)) {
                if (Directory.Exists(current)) {
                    DirectoryInfo di = new DirectoryInfo(current);
                    if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("Untrusted directory ancestor.");
                }
                string parent = Path.GetDirectoryName(current);
                if (String.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
        }

        private static object BuildNativeBoolResult(Type boolResultType, bool result, object resultObject, int statusCode,
            string errorCode, int errorCodeInt, string errorMessage)
        {
            if (boolResultType == null) return null;
            object instance = Activator.CreateInstance(boolResultType);
            WriteMemberValue(instance, "Result", result);
            WriteMemberValue(instance, "StatusCode", statusCode);
            if (resultObject != null) WriteMemberValue(instance, "ResultObject", resultObject);
            if (!String.IsNullOrEmpty(errorCode)) WriteMemberValue(instance, "ErrorCode", errorCode);
            if (errorCodeInt != 0) WriteMemberValue(instance, "ErrorCodeInt", errorCodeInt);
            if (!String.IsNullOrEmpty(errorMessage)) WriteMemberValue(instance, "ErrorMessage", errorMessage);
            return instance;
        }

        private static System.Collections.IList CreateTypedFscList(Type ifscProvidedType)
        {
            if (ifscProvidedType == null) return new System.Collections.Generic.List<object>();
            Type listType = typeof(System.Collections.Generic.List<>).MakeGenericType(ifscProvidedType);
            return (System.Collections.IList)Activator.CreateInstance(listType);
        }

        private static void BuildFscRequestPayload(object fscImportService, object session, bool forceRequireCert,
            out string requestJson, out string vin17, out System.Collections.Generic.Dictionary<string, string> neededDiagByKey)
        {
            vin17 = SessionVin(session);
            neededDiagByKey = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"vin\":\"").Append(EscapeJsonText(vin17)).Append("\",\"needed\":[");
            bool first = true;

            System.Collections.IEnumerable swtCodes = ReadMemberValue(fscImportService, "swtCodes") as System.Collections.IEnumerable;
            if (swtCodes == null) swtCodes = ReadMemberValue(fscImportService, "SwtCodes") as System.Collections.IEnumerable;
            if (swtCodes != null) {
                foreach (object code in swtCodes) {
                    if (code == null || ReadMemberValue(code, "Fsc") != null) continue;
                    int appNo = Convert.ToInt32(ReadMemberValue(code, "ApplicationNumber"), System.Globalization.CultureInfo.InvariantCulture);
                    int upgIdx = Convert.ToInt32(ReadMemberValue(code, "UpgradeIndex"), System.Globalization.CultureInfo.InvariantCulture);
                    string appHex = appNo.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
                    string upgHex = upgIdx.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
                    string key = appHex + upgHex;
                    string diag = TryResolveSwtDiagAddr(code, session, appNo, upgIdx);
                    if (!neededDiagByKey.ContainsKey(key)) neededDiagByKey[key] = diag;
                    bool requireCert = forceRequireCert;
                    if (!requireCert) {
                        object srcObj = ReadMemberValue(code, "Source");
                        if (srcObj != null && Convert.ToInt32(srcObj, System.Globalization.CultureInfo.InvariantCulture) == 1)
                            requireCert = true;
                    }
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"appNo\":\"").Append(appHex).Append("\",\"upgradeIndex\":\"").Append(upgHex).Append('"');
                    if (requireCert) sb.Append(",\"requireCert\":true");
                    string title = ReadMemberValue(code, "Description") as string;
                    if (!String.IsNullOrEmpty(title))
                        sb.Append(",\"title\":\"").Append(EscapeJsonText(title)).Append('"');
                    sb.Append('}');
                }
            }
            sb.Append("]}");
            requestJson = sb.ToString();
        }

        private static string TryResolveSwtDiagAddr(object activationCodeSwt, object session, int appNo, int upgIdx)
        {
            try {
                object swtAction = session != null ? ReadMemberValue(session, "SwtAction") : null;
                System.Collections.IEnumerable ecus = swtAction != null ? ReadMemberValue(swtAction, "Ecus") as System.Collections.IEnumerable : null;
                if (ecus != null) {
                    foreach (object ecuObj in ecus) {
                        if (ecuObj == null) continue;
                        int ecuDiag = -1;
                        object ecuIdent = ReadMemberValue(ecuObj, "EcuIdentifier");
                        object ecuDiagObj = ecuIdent != null ? ReadMemberValue(ecuIdent, "DiagAddrAsInt") : null;
                        if (ecuDiagObj != null) ecuDiag = Convert.ToInt32(ecuDiagObj, CultureInfo.InvariantCulture);

                        System.Collections.IEnumerable apps = ReadMemberValue(ecuObj, "SwtApplications") as System.Collections.IEnumerable;
                        if (apps == null) continue;
                        foreach (object appObj in apps) {
                            if (appObj == null) continue;
                            object idObj = ReadMemberValue(appObj, "Id");
                            if (idObj == null) continue;
                            int idAppNo = Convert.ToInt32(ReadMemberValue(idObj, "AppNo"), CultureInfo.InvariantCulture);
                            int idUpg = Convert.ToInt32(ReadMemberValue(idObj, "UpgradeIdx"), CultureInfo.InvariantCulture);
                            if (idAppNo != appNo || idUpg != upgIdx) continue;
                            object appDiagObj = ReadMemberValue(appObj, "DiagAddrAsInt");
                            int resolved = appDiagObj != null ? Convert.ToInt32(appDiagObj, CultureInfo.InvariantCulture) : ecuDiag;
                            if (resolved > 0 && resolved <= 0xFFFF)
                                return resolved.ToString("X2", CultureInfo.InvariantCulture);
                            if (ecuDiag > 0 && ecuDiag <= 0xFFFF)
                                return ecuDiag.ToString("X2", CultureInfo.InvariantCulture);
                        }
                    }
                }
            }
            catch (Exception) { }
            return TryReadEcuDiagAddr(activationCodeSwt);
        }

        private static string TryReadEcuDiagAddr(object activationCodeSwt)
        {
            try {
                object ecu = ReadMemberValue(activationCodeSwt, "Ecu");
                if (ecu != null) {
                    object addrObj = ReadMemberValue(ecu, "ID_SG_ADR");
                    if (addrObj != null) {
                        long addr = Convert.ToInt64(addrObj, System.Globalization.CultureInfo.InvariantCulture);
                        if (addr >= 0 && addr <= 0xFFFF)
                            return addr.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static void ApplyNeededDiagAddress(FscImportReplyItem item, string neededDiag)
        {
            if (item == null || String.IsNullOrEmpty(neededDiag)) return;
            if (String.IsNullOrEmpty(item.DiagnoseAddr) || String.Equals(item.DiagnoseAddr, "00", StringComparison.Ordinal))
                item.DiagnoseAddr = neededDiag;
        }

        private static void AppendHydratedFscItems(System.Collections.IList dest, FscImportReplyItem[] items, Type ifscProvidedType)
        {
            if (dest == null || items == null || items.Length == 0 || ifscProvidedType == null) return;
            Assembly coreAsm = ifscProvidedType.Assembly;
            Type fscProvidedType = FindTypeInDomain(coreAsm, "BMW.Rheingold.CoreFramework.DatabaseProvider.SWT.FSCProvided");
            Type fscItemType = FindTypeInDomain(coreAsm, "BMW.Rheingold.CoreFramework.DatabaseProvider.SWT.FscItemType");
            Type swIdType = FindTypeInDomain(coreAsm, "BMW.Rheingold.CoreFramework.DatabaseProvider.SWT.SwIdType");
            Type fscType = FindTypeInDomain(coreAsm, "BMW.Rheingold.CoreFramework.DatabaseProvider.SWT.FscType");
            Type certType = FindTypeInDomain(coreAsm, "BMW.Rheingold.CoreFramework.DatabaseProvider.SWT.CertType");
            if (fscProvidedType == null || fscItemType == null || swIdType == null || fscType == null)
                throw new TypeLoadException("FSCProvided");

            for (int i = 0; i < items.Length; i++) {
                FscImportReplyItem item = items[i];
                object swIdObj = Activator.CreateInstance(swIdType);
                WriteMemberValue(swIdObj, "ApplicationNo", item.ApplicationNoHex);
                WriteMemberValue(swIdObj, "UpgradeIndex", item.UpgradeIndexHex);

                object fscValObj = Activator.CreateInstance(fscType);
                WriteMemberValue(fscValObj, "Code", "Base64");
                WriteMemberValue(fscValObj, "Value", item.FscBase64);

                object itemObj = Activator.CreateInstance(fscItemType);
                WriteMemberValue(itemObj, "SwID", swIdObj);
                WriteMemberValue(itemObj, "Fsc", fscValObj);
                WriteMemberValue(itemObj, "DiagnoseAddr", String.IsNullOrEmpty(item.DiagnoseAddr) ? "00" : item.DiagnoseAddr);

                object providedObj = Activator.CreateInstance(fscProvidedType);
                WriteMemberValue(providedObj, "VinShort", item.VinShort ?? string.Empty);
                WriteMemberValue(providedObj, "FscItem", itemObj);
                if (certType != null && !String.IsNullOrEmpty(item.CertBase64)) {
                    object certObj = Activator.CreateInstance(certType);
                    WriteMemberValue(certObj, "Code", "Base64");
                    WriteMemberValue(certObj, "Value", item.CertBase64);
                    WriteMemberValue(providedObj, "Certificate", certObj);
                }
                dest.Add(providedObj);
            }
        }

        private static Type FindTypeInDomain(Assembly primaryAsm, string fullName)
        {
            if (primaryAsm != null) {
                Type t = primaryAsm.GetType(fullName, false);
                if (t != null) return t;
            }
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++) {
                Type t = loaded[i].GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }

        private static object ReadMemberValue(object target, string name)
        {
            if (target == null || String.IsNullOrEmpty(name)) return null;
            for (Type t = target.GetType(); t != null; t = t.BaseType) {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (p != null) return p.GetValue(target, null);
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(target);
            }
            return null;
        }

        private static void WriteMemberValue(object target, string name, object value)
        {
            if (target == null || String.IsNullOrEmpty(name)) return;
            for (Type t = target.GetType(); t != null; t = t.BaseType) {
                PropertyInfo p = t.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (p != null && p.CanWrite) { p.SetValue(target, value, null); return; }
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) { f.SetValue(target, value); return; }
            }
        }

        private static string EscapeJsonText(string value)
        {
            if (String.IsNullOrEmpty(value)) return string.Empty;
            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                if (c == '\\') sb.Append("\\\\");
                else if (c == '"') sb.Append("\\\"");
                else if (c < ' ') continue;
                else sb.Append(c);
            }
            return sb.ToString();
        }

        internal static string ExchangeProtection(AuthRequest request, string requestFilePath, Func<string> currentVin, CancellationToken cancellation,
            CaptureStore store, CaptureHandler capture)
        {
            if (request == null || request.Kind != "ProgrammingProtection") throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            return ExchangeFileReply(request, requestFilePath, currentVin, cancellation, store, capture, ReplyAdapter.ParseProtection);
        }

        internal static string ExchangeSfa(AuthRequest request, string requestFilePath, Func<string> currentVin, CancellationToken cancellation,
            CaptureStore store, CaptureHandler capture)
        {
            return ExchangeFileReply(request, requestFilePath, currentVin, cancellation, store, capture, ReplyAdapter.ParseSfaPackage);
        }

        internal static string ExchangeFileReply(AuthRequest request, string requestFilePath, Func<string> currentVin, CancellationToken cancellation,
            CaptureStore store, CaptureHandler capture, Func<AuthRequest, string, byte[]> parse)
        {
            Action verify = delegate {
                cancellation.ThrowIfCancellationRequested();
                request.Verify();
                if (!String.Equals(request.Vin, currentVin(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                if (AuthRequest.Hash(File.ReadAllBytes(requestFilePath)) != request.RequestSha256)
                    throw new InvalidOperationException(Strings.Get("ErrRequestChanged"));
            };
            verify();
            CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                verify();
                return new PreparedReply { TokenBytes = parse(request, text) };
            }, capture);
            try {
                verify();
                if (outcome.Reply == null || outcome.Reply.TokenBytes == null) throw new InvalidOperationException(Strings.Get("ErrReplyIncomplete"));
                return new UTF8Encoding(false, true).GetString(outcome.Reply.TokenBytes);
            }
            catch { store.Discard(request, outcome.SessionDirectory); throw; }
            finally { if (outcome.Reply != null && outcome.Reply.TokenBytes != null) Array.Clear(outcome.Reply.TokenBytes, 0, outcome.Reply.TokenBytes.Length); }
        }

        public static object BeginSec4DiagOuter(object owner, object outerDevice)
        {
            try { return sec4DiagResults.BeginOuter(owner, outerDevice); }
            catch (Exception) { return null; }
        }

        public static void AllowSec4DiagRetry(object scope)
        {
            try { sec4DiagResults.AllowRetry(scope); }
            catch (Exception) { }
        }

        public static void ObserveSec4DiagFinal(object scope, object currentEcuKom, object nativeResult)
        {
            try {
                Sec4DiagResultCompletion completion;
                if (!sec4DiagResults.TryComplete(scope, currentEcuKom, nativeResult, out completion)) return;
                NativeResultData result = NativeResultData.ReadSec4Diag(completion);
                if (result != null) NativeResultPresenter.Show(completion.Request, result);
            }
            catch (Exception) { }
        }

        public static void EndSec4DiagOuter(object scope)
        {
            try { sec4DiagResults.EndOuter(scope); }
            catch (Exception) { }
        }

        public static object BeginSec4DiagAttempt(object ecu, object actualDevice)
        {
            try { return sec4DiagResults.BeginAttempt(ecu, actualDevice); }
            catch (Exception) { return null; }
        }

        public static void CompleteSec4DiagAttempt(object attempt, object nativeResult)
        {
            try { sec4DiagResults.CompleteAttempt(attempt, nativeResult); }
            catch (Exception) { }
        }

        public static void EndSec4DiagAttempt(object attempt)
        {
            try { sec4DiagResults.EndAttempt(attempt); }
            catch (Exception) { }
        }

        public static void ObserveSec4DiagProof(object ecu, object actualDevice, object actualHandler, bool nativeAccepted)
        {
            try { sec4DiagResults.ObserveProof(ecu, actualDevice, actualHandler, nativeAccepted); }
            catch (Exception) { }
        }

        internal static string ExchangeToken(AuthRequest request, object session, Func<string> currentVin, CancellationToken cancellation,
            CaptureStore store, TokenReplyRegistry registry, CaptureHandler capture)
        {
            cancellation.ThrowIfCancellationRequested();
            registry.Reserve(session, request, currentVin(), cancellation);
            bool completed = false;
            try {
                CaptureOutcome outcome = Collect(request, store, delegate(string text) {
                    cancellation.ThrowIfCancellationRequested();
                    if (!String.Equals(currentVin(), request.Vin, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    return new PreparedReply { TokenBytes = request.Kind == "ProgrammingProtection" ? ReplyAdapter.ParseProtection(request, text) : ReplyAdapter.ParseToken(request, text) };
                }, capture);
                try {
                    cancellation.ThrowIfCancellationRequested();
                    if (!String.Equals(currentVin(), request.Vin, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Strings.Get("ErrReqVehicleMismatch"));
                    string directory = registry.Attach(session, outcome.SessionDirectory);
                    cancellation.ThrowIfCancellationRequested(); completed = true; return directory;
                }
                catch { store.Discard(request, outcome.SessionDirectory); throw; }
                finally { if (outcome.Reply != null && outcome.Reply.TokenBytes != null) Array.Clear(outcome.Reply.TokenBytes, 0, outcome.Reply.TokenBytes.Length); }
            }
            finally { if (!completed) registry.FinishCapture(session, null, false, request.RequestId); }
        }

        public static void ConfirmTokenRequestExported(object session, string directory, string savedPath)
        {
            if (directory != null) tokenRegistry.Value.Confirm(session, directory, savedPath);
        }

        public static void FinishTokenCapture(object session, string directory, bool completed)
        {
            if (directory != null) tokenRegistry.Value.FinishCapture(session, directory, completed);
        }

        public static bool TryGetTokenReplyPath(object session, out string path)
        {
            path = null;
            NativeTokenImportScope scope = NativeTokenImportScope.Current(session) as NativeTokenImportScope;
            return tokenRegistry.IsValueCreated && tokenRegistry.Value.TryAcquire(session, delegate { return SessionVin(session); }, out path, scope, scope == null ? "SecureToken" : scope.Kind);
        }

        public static void BeginTokenReplyProcessing(object session, string path)
        {
            if (tokenRegistry.IsValueCreated) tokenRegistry.Value.CheckParser(session, path, delegate { return SessionVin(session); }, true);
        }

        public static void CheckTokenReplyProcessing(object session, string path)
        {
            if (tokenRegistry.IsValueCreated) tokenRegistry.Value.CheckParser(session, path, delegate { return SessionVin(session); }, false);
        }

        public static void TokenSelectionFinished(string path, bool success)
        {
            if (tokenRegistry.IsValueCreated) tokenRegistry.Value.SelectionFinished(path, success);
        }

        public static void ReleaseOwnedTokenReplyFile(string path)
        {
            if (tokenRegistry.IsValueCreated) tokenRegistry.Value.Release(path);
        }

        public static object BeginNativeTokenImport(object session)
        {
            return NativeTokenImportScope.Begin(session);
        }

        public static object BeginProtectionImport(object session)
        {
            string requestId = tokenRegistry.IsValueCreated ? tokenRegistry.Value.GetPendingRequestId(session, "ProgrammingProtection") : null;
            return NativeTokenImportScope.Begin(session, "ProgrammingProtection", requestId);
        }

        public static void EndProtectionImport(object session, object scope)
        {
            NativeTokenImportScope activeScope = scope as NativeTokenImportScope;
            if (activeScope == null || activeScope.Kind != "ProgrammingProtection" || !Object.ReferenceEquals(activeScope.Owner, session) ||
                !Object.ReferenceEquals(NativeTokenImportScope.Current(session), scope)) return;
            try {
                if (tokenRegistry.IsValueCreated) {
                    tokenRegistry.Value.FinishNativeImport(session, scope);
                    tokenRegistry.Value.FinishPendingCapture(session, activeScope.PendingRequestId, "ProgrammingProtection");
                }
            }
            finally { NativeTokenImportScope.End(scope); }
        }

        public static object BeginSfaPlanning(object session) { return SfaPlanningGuard.Begin(session); }
        public static void CheckSfaPlanningResult(object nativeResult, object scope) { SfaPlanningGuard.CheckResult(nativeResult, scope); }
        public static void CompleteSfaPlanning(object scope) { SfaPlanningGuard.Complete(scope); }
        public static void EndSfaPlanning(object scope) { SfaPlanningGuard.End(scope); }

        public static void EndNativeTokenImport(object scope)
        {
            try {
                NativeTokenImportScope activeScope = scope as NativeTokenImportScope;
                if (activeScope != null && tokenRegistry.IsValueCreated)
                    tokenRegistry.Value.FinishNativeImport(activeScope.Owner, scope);
            }
            catch (Exception) { }
            finally { NativeTokenImportScope.End(scope); }
        }

        public static bool PresentTokenNativeResult(object scope, object nativeResult)
        {
            if (!tokenRegistry.IsValueCreated) return false;
            NativeTokenImportScope activeScope = scope as NativeTokenImportScope;
            if (activeScope == null || !Object.ReferenceEquals(NativeTokenImportScope.Current(activeScope.Owner), scope)) return false;
            return NativeResultPresenter.TryPresent(tokenRegistry.Value, activeScope.Owner, scope,
                delegate { return SessionVin(activeScope.Owner); }, nativeResult, NativeResultPresenter.Show);
        }

        private static string SessionVin(object session)
        {
            object vehicle = SessionProperty(session, "Vehicle");
            string value = null;
            if (vehicle != null) {
                if (!NativeResultReader.TryReadString(vehicle, "VIN17", out value) || String.IsNullOrEmpty(value))
                    NativeResultReader.TryReadString(vehicle, "VIN", out value);
            }
            if (String.IsNullOrEmpty(value)) throw new InvalidOperationException(Strings.Get("ErrCannotReadVehicle"));
            return value;
        }

        private static CancellationToken SessionCancellation(object session)
        {
            object value = SessionProperty(session, "CancellationToken");
            if (value == null) return CancellationToken.None;
            if (!(value is CancellationToken)) throw new InvalidOperationException(Strings.Get("ErrCannotReadSession"));
            return (CancellationToken)value;
        }

        private static object SessionProperty(object session, string name)
        {
            if (session == null) throw new InvalidOperationException(Strings.Get("ErrRequestMismatch"));
            PropertyInfo property = null;
            for (Type type = session.GetType(); type != null && property == null; type = type.BaseType)
                property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            return property == null ? null : property.GetValue(session, null);
        }

        internal static CaptureOutcome Collect(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare, CaptureHandler capture)
        {
            if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
                throw new InvalidOperationException(Strings.Get("ErrBusyAuth"));
            try {
                CaptureOutcome outcome = capture(request, store, prepare);
                if (outcome != null && outcome.Action == CaptureAction.TimedOut) throw new TimeoutException(Strings.Get("ErrWaitTimeout"));
                if (outcome == null || outcome.Action != CaptureAction.Saved) throw new OperationCanceledException(Strings.Get("ErrCancelled"));
                return outcome;
            }
            finally { Interlocked.Exchange(ref active, 0); }
        }

        internal static CaptureOutcome Show(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare)
        {
            return Show(request, store, prepare, CancellationToken.None);
        }

        internal static CaptureOutcome Show(AuthRequest request, CaptureStore store, Func<string, PreparedReply> prepare, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            string autoPayload;
            PreparedReply autoReply;
            if (VehicleBagFeeder.TryAutoFeed(request, prepare, out autoPayload, out autoReply)) {
                try {
                    string sessionDir = store.Save(request, autoPayload, delegate {
                        cancellation.ThrowIfCancellationRequested();
                    });
                    WorkbenchRuntimeStatus.RecordAutoFeed(request.Vin, request.Kind);
                    return new CaptureOutcome {
                        Action = CaptureAction.Saved,
                        SessionDirectory = sessionDir,
                        Reply = autoReply
                    };
                }
                catch {
                    if (autoReply != null && autoReply.TokenBytes != null) {
                        Array.Clear(autoReply.TokenBytes, 0, autoReply.TokenBytes.Length);
                    }
                    throw;
                }
            }
            UserSettings settings = UserSettings.Load();
            if (!String.IsNullOrEmpty(settings.Language))
                Strings.CurrentLanguage = Strings.ParseLanguage(settings.Language);
            TimeSpan timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);

            Application app = Application.Current;
            if (app != null && !app.Dispatcher.HasShutdownStarted) {
                Func<CaptureOutcome> show = delegate {
                    AuthWindow window = new AuthWindow(request, store, prepare, cancellation, timeout, settings);
                    if (app.MainWindow != null && app.MainWindow.IsVisible && app.MainWindow.WindowState != WindowState.Minimized)
                        window.Owner = app.MainWindow;
                    window.ShowDialog();
                    return window.Outcome;
                };
                return app.Dispatcher.CheckAccess() ? show() : app.Dispatcher.Invoke(show);
            }

            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) {
                AuthWindow window = new AuthWindow(request, store, prepare, cancellation, timeout, settings);
                window.ShowDialog();
                return window.Outcome;
            }
            CaptureOutcome outcome = null;
            Exception failure = null;
            Thread ui = new Thread(delegate() {
                try { AuthWindow window = new AuthWindow(request, store, prepare, cancellation, timeout, settings); window.ShowDialog(); outcome = window.Outcome; }
                catch (Exception error) { failure = error; }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();
            if (failure != null) throw new InvalidOperationException(Strings.Get("ErrOpenWindow"), failure);
            return outcome;
        }
    }
}
