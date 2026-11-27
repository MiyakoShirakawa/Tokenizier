using System;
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
        private static readonly object discardGate = new object();
        private readonly string root;
        internal CaptureStore(string rootPath) { root = Path.GetFullPath(rootPath); }

        internal static string DefaultRoot
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "BridgeMobility", "IstaManualAuth", "Sessions");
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
            TokenReplyRegistry registry = new TokenReplyRegistry(new CaptureStore(CaptureStore.DefaultRoot),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BridgeMobility", "IstaManualAuth", "Work"));
            AppDomain.CurrentDomain.ProcessExit += delegate { registry.Dispose(); };
            return registry;
        });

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
            return ExchangeSec4Diag(captured, route, readVin, readKey, check, new CaptureStore(CaptureStore.DefaultRoot), Show, binder, responseWrapperType);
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
                string reply = ExchangeFileReply(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                    new CaptureStore(CaptureStore.DefaultRoot),
                    delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); },
                    parse);
                succeeded = true;
                return reply;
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
            return ExchangeSfa(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); });
        }

        public static object BeginProtectionCapture(object session) { return ProtectionCaptureScope.Begin(session); }
        public static void EndProtectionCapture(object scope) { ProtectionCaptureScope.End(scope); }

        public static string ReceiveProtectionReply(string requestFilePath, object session)
        {
            CancellationToken cancellation = SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request = AuthRequest.FromProtectionFile(requestFilePath);
            return ExchangeProtection(request, requestFilePath, delegate { return SessionVin(session); }, cancellation,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value, CaptureStore store, Func<string, PreparedReply> prepare) { return Show(value, store, prepare, cancellation); });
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

        public static object TryCollectRepFscFromWatch(object fscImportService, object session, Type ifscProvidedType)
        {
            UserSettings settings = UserSettings.Load();
            string watchDir = settings != null && settings.WatchEnabled ? settings.WatchDirectory : null;
            return CollectRepFscFromDirectory(fscImportService, session, ifscProvidedType, watchDir);
        }

        internal static object CollectRepFscFromDirectory(object fscImportService, object session, Type ifscProvidedType, string watchDirectory)
        {
            System.Collections.IList resultList = CreateTypedFscList(ifscProvidedType);
            if (fscImportService == null || String.IsNullOrWhiteSpace(watchDirectory) || !Directory.Exists(watchDirectory))
                return resultList;

            DirectoryInfo di = new DirectoryInfo(watchDirectory);
            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                return resultList;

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
                            for (int k = 0; k < items.Length; k++) {
                                string id = items[k].ApplicationNoHex + items[k].UpgradeIndexHex;
                                if (!neededDiagByKey.ContainsKey(id) || !matchedKeys.Add(id)) continue;
                                ApplyNeededDiagAddress(items[k], neededDiagByKey[id]);
                                collected.Add(items[k]);
                            }
                        }
                        catch (Exception) { }
                    }
                }
                catch (Exception) { }
            }

            AppendHydratedFscItems(resultList, collected.ToArray(), ifscProvidedType);
            return resultList;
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
            UserSettings settings = UserSettings.Load();
            if (!String.IsNullOrEmpty(settings.Language))
                Strings.CurrentLanguage = Strings.ParseLanguage(settings.Language);
            TimeSpan timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);

            Application app = Application.Current;
            if (app != null && !app.Dispatcher.HasShutdownStarted) {
                Func<CaptureOutcome> show = delegate {
                    AuthWindow window = new AuthWindow(request, store, prepare, cancellation, timeout, settings);
                    if (app.MainWindow != null && app.MainWindow.IsVisible) window.Owner = app.MainWindow;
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
