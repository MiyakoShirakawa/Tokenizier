using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using BMW.Rheingold.CoreFramework.Sec4Diag;
using BMW.Rheingold.CoreFramework.Contracts.Vehicle;
using BMW.Rheingold.InfoProvider;
using BMW.Rheingold.InfoProvider.Sec4Diag.Models;
using Org.BouncyCastle.X509;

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

        private AuthRequest(string kind,string text,byte[] bytes,string vin,string fileName)
        {
            RequestId=Guid.NewGuid().ToString("N"); Kind=kind; Payload=text;
            PayloadBytes=(byte[])bytes.Clone(); Vin=vin??String.Empty;
            DefaultFileName=Path.GetFileName(fileName); RequestSha256=Hash(PayloadBytes);
            GeneratedAtUtc=DateTime.UtcNow;
        }

        internal static string Hash(byte[] bytes)
        {
            using(SHA256 hash=SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }

        internal void Verify()
        {
            if (Hash(PayloadBytes)!=RequestSha256) throw new InvalidOperationException("认证请求已改变，请重新生成。");
        }

        internal static AuthRequest FromSec4Diag(object value)
        {
            if (value == null || value.GetType().FullName !=
                "BMW.Rheingold.CoreFramework.Sec4Diag.Sec4DiagRequestData")
                throw new InvalidOperationException("无法生成认证请求。");

            string text = JsonConvert.SerializeObject(value, Formatting.Indented);
            JObject model = JObject.Parse(text);
            return Create("Sec4Diag", text, new UTF8Encoding(false, true).GetBytes(text),
                (string)model["vin17"], "ISTA_认证请求.json");
        }

        internal static AuthRequest FromTokenFile(string path, string nativeFileName = null)
        {
            return FromFile(path,nativeFileName,"SecureToken");
        }

        internal static AuthRequest FromSfaFile(string path)
        {
            return FromFile(path,null,"SfaPackage");
        }

        internal static AuthRequest FromProtectionFile(string path,string nativeFileName=null)
        {
            return FromFile(path,nativeFileName,"ProgrammingProtection");
        }

        private static AuthRequest FromFile(string path,string nativeFileName,string kind)
        {
            FileInfo file = new FileInfo(path);
            if (!file.Exists || file.Length == 0 || file.Length > 8 * 1024 * 1024)
                throw new InvalidOperationException("无法读取认证请求。");

            byte[] bytes = File.ReadAllBytes(file.FullName);
            string text;
            using (MemoryStream stream = new MemoryStream(bytes, false))
            using (StreamReader reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                text = reader.ReadToEnd();
            JObject model = JObject.Parse(text);
            string vin = (string)model["VIN17"] ?? (string)model["vin17"];
            return Create(kind, text, bytes, vin, nativeFileName??file.Name);
        }

        internal static AuthRequest Create(string kind, string text, byte[] bytes, string vin, string fileName)
        {
            return new AuthRequest(kind,text,bytes,vin,fileName);
        }
    }

    internal sealed class CaptureStore
    {
        private static readonly object discardGate=new object();
        private readonly string root;
        internal CaptureStore(string rootPath) { root = Path.GetFullPath(rootPath); }

        internal static string DefaultRoot
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "BridgeMobility", "IstaManualAuth", "Sessions"); }
        }

        internal string Save(AuthRequest request, string reply)
        {
            return Save(request, reply, null);
        }

        internal string Save(AuthRequest request, string reply, Action validateBeforeCommit)
        {
            if (request == null || String.IsNullOrWhiteSpace(reply) || reply.Length > 1024 * 1024)
                throw new InvalidOperationException("请填写认证回复。");
            request.Verify();
            Guid id;
            if (!Guid.TryParseExact(request.RequestId, "N", out id))
                throw new InvalidOperationException("认证请求已失效。");

            byte[] replyBytes = new UTF8Encoding(false, true).GetBytes(reply);
            byte[] requestBytes = request.PayloadBytes;
            byte[] entropy=ReplyEntropy(request);
            byte[] protectedReply;
            try { protectedReply = ProtectedData.Protect(replyBytes, entropy, DataProtectionScope.CurrentUser); }
            finally { Array.Clear(replyBytes, 0, replyBytes.Length); }

            OwnedFiles.EnsureDirectory(root,root);
            string directory = Path.Combine(root, id.ToString("N"));
            if (Directory.Exists(directory)) throw new IOException("本次回复已保存。");
            OwnedFiles.EnsureDirectory(root,directory);
            try
            {
                WriteNew(Path.Combine(directory, "request.json"), requestBytes);
                WriteNew(Path.Combine(directory, "reply.dpapi"), protectedReply);
                string metadata = JsonConvert.SerializeObject(new {
                    schemaVersion = 3, requestId = request.RequestId, kind = request.Kind,
                    vin = request.Vin, createdAtUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    generatedAtUtc = request.GeneratedAtUtc.ToString("o", CultureInfo.InvariantCulture),
                    nativeFileName = request.DefaultFileName,
                    requestSha256 = request.RequestSha256,
                    replyProtection = "DPAPI.CurrentUser", authenticationCompleted = false
                }, Formatting.Indented);
                WriteNew(Path.Combine(directory, "session.json"), new UTF8Encoding(false).GetBytes(metadata));
                if (validateBeforeCommit != null) validateBeforeCommit();
                return directory;
            }
            catch
            {
                foreach (string name in new[] { "session.json", "reply.dpapi", "request.json" })
                {
                    string ownedFile = Path.Combine(directory, name);
                    if (File.Exists(ownedFile)) File.Delete(ownedFile);
                }
                Directory.Delete(directory, false);
                throw;
            }
            finally { Array.Clear(protectedReply, 0, protectedReply.Length); }
        }

        internal void Discard(AuthRequest request,string directory)
        {
            if(directory==null) return;
            string expected=Path.Combine(root,request.RequestId);
            if(!String.Equals(Path.GetFullPath(directory),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("无法匹配认证请求。");
            lock(discardGate) try {
                OwnedFiles.CheckPath(root,expected);
                if(!Directory.Exists(expected)) return;
                foreach(string name in new[] {"session.json","reply.dpapi","request.json"}) {
                    string path=Path.Combine(expected,name);OwnedFiles.CheckPath(root,path);File.Delete(path);
                }
                string exports=Path.Combine(expected,"request-export");
                OwnedFiles.CheckPath(root,exports);
                if(Directory.Exists(exports) && Directory.GetFileSystemEntries(exports).Length==0) Directory.Delete(exports,false);
                if(Directory.GetFileSystemEntries(expected).Length==0) Directory.Delete(expected,false);
            } catch(DirectoryNotFoundException) { }
        }

        internal static void ExportRequest(AuthRequest request, string path)
        {
            request.Verify();
            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                stream.Write(request.PayloadBytes, 0, request.PayloadBytes.Length);
        }

        internal string ReadReply(AuthRequest request,string directory)
        {
            request.Verify();
            string expected=Path.Combine(root,request.RequestId);
            if (!String.Equals(Path.GetFullPath(directory),expected,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("无法匹配认证请求。");
            OwnedFiles.CheckPath(root,expected);
            string input=Path.Combine(expected,"request.json"), protectedFile=Path.Combine(expected,"reply.dpapi");
            OwnedFiles.CheckPath(root,input); OwnedFiles.CheckPath(root,protectedFile);
            string metadataPath=Path.Combine(expected,"session.json"); OwnedFiles.CheckPath(root,metadataPath);
            JObject metadata=JObject.Parse(File.ReadAllText(metadataPath));
            if (metadata["schemaVersion"]==null || metadata["schemaVersion"].Type!=JTokenType.Integer || (long)metadata["schemaVersion"]!=3 ||
                (string)metadata["requestId"]!=request.RequestId || (string)metadata["requestSha256"]!=request.RequestSha256 ||
                (string)metadata["kind"]!=request.Kind || (string)metadata["vin"]!=request.Vin ||
                AuthRequest.Hash(File.ReadAllBytes(input))!=request.RequestSha256)
                throw new InvalidOperationException("认证请求已改变，请重新生成。");
            byte[] entropy=ReplyEntropy(request);
            byte[] clear=ProtectedData.Unprotect(File.ReadAllBytes(protectedFile),entropy,DataProtectionScope.CurrentUser);
            try { return new UTF8Encoding(false,true).GetString(clear); }
            finally { Array.Clear(clear,0,clear.Length); }
        }

        private static void WriteNew(string path, byte[] bytes)
        {
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                stream.Write(bytes, 0, bytes.Length);
        }

        private static byte[] ReplyEntropy(AuthRequest request)
        {
            using(SHA256 sha=SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(
                "Bridge.IstaManualAuth.Reply.v3\n"+request.RequestId+"\n"+request.RequestSha256));
        }
    }

    public static class EntryPoints
    {
        private static int active;
        private static readonly Sec4DiagResultRegistry sec4DiagResults=new Sec4DiagResultRegistry();
        internal delegate CaptureOutcome CaptureHandler(AuthRequest request,CaptureStore store,Func<string,PreparedReply> prepare);
        private static readonly Lazy<TokenReplyRegistry> tokenRegistry=new Lazy<TokenReplyRegistry>(delegate {
            TokenReplyRegistry registry=new TokenReplyRegistry(new CaptureStore(CaptureStore.DefaultRoot),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"BridgeMobility","IstaManualAuth","Work"));
            AppDomain.CurrentDomain.ProcessExit+=delegate {registry.Dispose();};
            return registry;
        });

        public static WebCallResponse<Sec4DiagResponseData> ReceiveSec4Diag(Sec4DiagRequestData request,ISec4DiagHandler handler,IVciDevice device,string route)
        {
            if(handler==null || device==null) throw new InvalidOperationException("无法匹配认证请求。");
            AuthRequest captured=AuthRequest.FromSec4Diag(request);
            Func<string> readKey=delegate {
                var key=request.CertReqProfile=="crp_subCA_4ISTA" ? (handler.IstaKeyPair==null?null:handler.IstaKeyPair.Public) :
                    request.CertReqProfile=="crp_PERS_Workshop_4_CUST_Programming" ? handler.EdiabasPublicKey : null;
                if(key==null) throw new InvalidOperationException("请重新生成认证请求。");
                return Convert.ToBase64String(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(key).GetDerEncoded());
            };
            Action check=delegate {
                if(AuthRequest.FromSec4Diag(request).RequestSha256!=captured.RequestSha256)
                    throw new InvalidOperationException("认证请求已改变，请重新生成。");
            };
            return ExchangeSec4Diag(captured,route,delegate {return device.VIN;},readKey,check,new CaptureStore(CaptureStore.DefaultRoot),Show,
                delegate(AuthRequest value,Action verify) {
                    try {
                        sec4DiagResults.BindCurrent(value,device,handler,delegate(object candidate) {
                            verify();
                            IVciDevice actual=candidate as IVciDevice;
                            return actual!=null && String.Equals(actual.VIN,value.Vin,StringComparison.OrdinalIgnoreCase);
                        });
                    }
                    catch(Exception) { }
                });
        }

        internal static WebCallResponse<Sec4DiagResponseData> ExchangeSec4Diag(AuthRequest request,string route,
            Func<string> currentVin,Func<string> currentKey,Action checkRequest,CaptureStore store,CaptureHandler capture,
            Action<AuthRequest,Action> bindContext=null)
        {
            string expectedKey=(string)ReplyAdapter.ReadObject(request.Payload)["publicKey"];
            Action verify=delegate {
                request.Verify();checkRequest();
                if(!String.Equals(request.Vin,currentVin(),StringComparison.OrdinalIgnoreCase) ||
                    AuthRequest.Hash(Convert.FromBase64String(expectedKey))!=AuthRequest.Hash(Convert.FromBase64String(currentKey())))
                    throw new InvalidOperationException("认证请求已改变，请重新生成。");
            };
            verify();
            if(bindContext!=null) bindContext(request,verify);
            CaptureOutcome outcome=Collect(request,store,delegate(string text) {verify();return new PreparedReply {CertificateResponse=ReplyAdapter.ParseSec4Diag(request,text,route)};},capture);
            try {
                verify();
                if(outcome.Reply==null || outcome.Reply.CertificateResponse==null) throw new InvalidOperationException("回复内容不完整。");
                return new WebCallResponse<Sec4DiagResponseData> {Response=outcome.Reply.CertificateResponse};
            }
            catch {store.Discard(request,outcome.SessionDirectory);throw;}
        }

        public static string CaptureTokenFile(string path,string nativeFileName,object session,bool isBackground)
        {
            if(isBackground) return null;
            CancellationToken cancellation=SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request=ProtectionCaptureScope.IsCurrent(session) ? AuthRequest.FromProtectionFile(path,nativeFileName) : AuthRequest.FromTokenFile(path,nativeFileName);
            TokenReplyRegistry registry=tokenRegistry.Value;
            return ExchangeToken(request,session,delegate {return SessionVin(session);},cancellation,new CaptureStore(CaptureStore.DefaultRoot),registry,
                delegate(AuthRequest value,CaptureStore store,Func<string,PreparedReply> prepare) {return Show(value,store,prepare,cancellation);});
        }

        public static string ReceiveSfaReply(string requestFilePath,string originalRequest,object session)
        {
            CancellationToken cancellation=SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request=AuthRequest.FromSfaFile(requestFilePath);
            if(!String.Equals(request.Payload,originalRequest,StringComparison.Ordinal))
                throw new InvalidOperationException("认证请求已改变，请重新生成。");
            return ExchangeSfa(request,requestFilePath,delegate {return SessionVin(session);},cancellation,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value,CaptureStore store,Func<string,PreparedReply> prepare) {return Show(value,store,prepare,cancellation);});
        }

        public static object BeginProtectionCapture(object session) {return ProtectionCaptureScope.Begin(session);}
        public static void EndProtectionCapture(object scope) {ProtectionCaptureScope.End(scope);}

        public static string ReceiveProtectionReply(string requestFilePath,object session)
        {
            CancellationToken cancellation=SessionCancellation(session);
            cancellation.ThrowIfCancellationRequested();
            AuthRequest request=AuthRequest.FromProtectionFile(requestFilePath);
            return ExchangeProtection(request,requestFilePath,delegate {return SessionVin(session);},cancellation,
                new CaptureStore(CaptureStore.DefaultRoot),
                delegate(AuthRequest value,CaptureStore store,Func<string,PreparedReply> prepare) {return Show(value,store,prepare,cancellation);});
        }

        internal static string ExchangeProtection(AuthRequest request,string requestFilePath,Func<string> currentVin,CancellationToken cancellation,
            CaptureStore store,CaptureHandler capture)
        {
            if(request==null || request.Kind!="ProgrammingProtection") throw new InvalidOperationException("无法匹配认证请求。");
            return ExchangeFileReply(request,requestFilePath,currentVin,cancellation,store,capture,ReplyAdapter.ParseProtection);
        }

        internal static string ExchangeSfa(AuthRequest request,string requestFilePath,Func<string> currentVin,CancellationToken cancellation,
            CaptureStore store,CaptureHandler capture)
        {
            return ExchangeFileReply(request,requestFilePath,currentVin,cancellation,store,capture,ReplyAdapter.ParseSfaPackage);
        }

        private static string ExchangeFileReply(AuthRequest request,string requestFilePath,Func<string> currentVin,CancellationToken cancellation,
            CaptureStore store,CaptureHandler capture,Func<AuthRequest,string,byte[]> parse)
        {
            Action verify=delegate {
                cancellation.ThrowIfCancellationRequested();
                request.Verify();
                if(!String.Equals(request.Vin,currentVin(),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("请求与当前车辆不匹配。");
                if(AuthRequest.Hash(File.ReadAllBytes(requestFilePath))!=request.RequestSha256)
                    throw new InvalidOperationException("认证请求已改变，请重新生成。");
            };
            verify();
            CaptureOutcome outcome=Collect(request,store,delegate(string text) {
                verify();
                return new PreparedReply {TokenBytes=parse(request,text)};
            },capture);
            try {
                verify();
                if(outcome.Reply==null || outcome.Reply.TokenBytes==null) throw new InvalidOperationException("回复内容不完整。");
                // The native caller owns saving and consuming the original response.
                return new UTF8Encoding(false,true).GetString(outcome.Reply.TokenBytes);
            }
            catch {store.Discard(request,outcome.SessionDirectory);throw;}
            finally {if(outcome.Reply!=null && outcome.Reply.TokenBytes!=null) Array.Clear(outcome.Reply.TokenBytes,0,outcome.Reply.TokenBytes.Length);}
        }

        public static object BeginSec4DiagOuter(object owner,object outerDevice)
        {
            try {return sec4DiagResults.BeginOuter(owner,outerDevice);}
            catch(Exception) {return null;}
        }

        public static void AllowSec4DiagRetry(object scope)
        {
            try {sec4DiagResults.AllowRetry(scope);}
            catch(Exception) { }
        }

        public static void ObserveSec4DiagFinal(object scope,object currentEcuKom,object nativeResult)
        {
            try {
                Sec4DiagResultCompletion completion;
                if(!sec4DiagResults.TryComplete(scope,currentEcuKom,nativeResult,out completion)) return;
                NativeResultData result=NativeResultData.ReadSec4Diag(completion);
                if(result!=null) NativeResultPresenter.Show(completion.Request,result);
            }
            catch(Exception) { }
        }

        public static void EndSec4DiagOuter(object scope)
        {
            try {sec4DiagResults.EndOuter(scope);}
            catch(Exception) { }
        }

        public static object BeginSec4DiagAttempt(object ecu,object actualDevice)
        {
            try {return sec4DiagResults.BeginAttempt(ecu,actualDevice);}
            catch(Exception) {return null;}
        }

        public static void CompleteSec4DiagAttempt(object attempt,object nativeResult)
        {
            try {sec4DiagResults.CompleteAttempt(attempt,nativeResult);}
            catch(Exception) { }
        }

        public static void EndSec4DiagAttempt(object attempt)
        {
            try {sec4DiagResults.EndAttempt(attempt);}
            catch(Exception) { }
        }

        public static void ObserveSec4DiagProof(object ecu,object actualDevice,object actualHandler,bool nativeAccepted)
        {
            try {sec4DiagResults.ObserveProof(ecu,actualDevice,actualHandler,nativeAccepted);}
            catch(Exception) { }
        }

        internal static string ExchangeToken(AuthRequest request,object session,Func<string> currentVin,CancellationToken cancellation,
            CaptureStore store,TokenReplyRegistry registry,CaptureHandler capture)
        {
            cancellation.ThrowIfCancellationRequested();
            registry.Reserve(session,request,currentVin(),cancellation);
            bool completed=false;
            try {
                CaptureOutcome outcome=Collect(request,store,delegate(string text) {
                    cancellation.ThrowIfCancellationRequested();
                    if(!String.Equals(currentVin(),request.Vin,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请求与当前车辆不匹配。");
                    return new PreparedReply {TokenBytes=request.Kind=="ProgrammingProtection" ? ReplyAdapter.ParseProtection(request,text) : ReplyAdapter.ParseToken(request,text)};
                },capture);
                try {
                    cancellation.ThrowIfCancellationRequested();
                    if(!String.Equals(currentVin(),request.Vin,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("请求与当前车辆不匹配。");
                    string directory=registry.Attach(session,outcome.SessionDirectory);
                    cancellation.ThrowIfCancellationRequested();completed=true;return directory;
                }
                catch {store.Discard(request,outcome.SessionDirectory);throw;}
                finally {if(outcome.Reply!=null && outcome.Reply.TokenBytes!=null) Array.Clear(outcome.Reply.TokenBytes,0,outcome.Reply.TokenBytes.Length);}
            }
            finally {if(!completed) registry.FinishCapture(session,null,false,request.RequestId);}
        }

        public static void ConfirmTokenRequestExported(object session,string directory,string savedPath)
        {
            if(directory!=null) tokenRegistry.Value.Confirm(session,directory,savedPath);
        }

        public static void FinishTokenCapture(object session,string directory,bool completed)
        {
            if(directory!=null) tokenRegistry.Value.FinishCapture(session,directory,completed);
        }

        public static bool TryGetTokenReplyPath(object session,out string path)
        {
            path=null;
            NativeTokenImportScope scope=NativeTokenImportScope.Current(session) as NativeTokenImportScope;
            return tokenRegistry.IsValueCreated && tokenRegistry.Value.TryAcquire(session,delegate {return SessionVin(session);},out path,scope,scope==null?"SecureToken":scope.Kind);
        }

        public static void BeginTokenReplyProcessing(object session,string path)
        {
            if(tokenRegistry.IsValueCreated) tokenRegistry.Value.CheckParser(session,path,delegate {return SessionVin(session);},true);
        }

        public static void CheckTokenReplyProcessing(object session,string path)
        {
            if(tokenRegistry.IsValueCreated) tokenRegistry.Value.CheckParser(session,path,delegate {return SessionVin(session);},false);
        }

        public static void TokenSelectionFinished(string path,bool success)
        {
            if(tokenRegistry.IsValueCreated) tokenRegistry.Value.SelectionFinished(path,success);
        }

        public static void ReleaseOwnedTokenReplyFile(string path)
        {
            if(tokenRegistry.IsValueCreated) tokenRegistry.Value.Release(path);
        }

        public static object BeginNativeTokenImport(object session)
        {
            return NativeTokenImportScope.Begin(session);
        }

        public static object BeginProtectionImport(object session)
        {
            string requestId=tokenRegistry.IsValueCreated ? tokenRegistry.Value.GetPendingRequestId(session,"ProgrammingProtection") : null;
            return NativeTokenImportScope.Begin(session,"ProgrammingProtection",requestId);
        }

        public static void EndProtectionImport(object session,object scope)
        {
            NativeTokenImportScope activeScope=scope as NativeTokenImportScope;
            if(activeScope==null || activeScope.Kind!="ProgrammingProtection" || !Object.ReferenceEquals(activeScope.Owner,session) ||
                !Object.ReferenceEquals(NativeTokenImportScope.Current(session),scope)) return;
            try {
                if(tokenRegistry.IsValueCreated) {
                    tokenRegistry.Value.FinishNativeImport(session,scope);
                    tokenRegistry.Value.FinishPendingCapture(session,activeScope.PendingRequestId,"ProgrammingProtection");
                }
            }
            finally {NativeTokenImportScope.End(scope);}
        }

        public static object BeginSfaPlanning(object session) {return SfaPlanningGuard.Begin(session);}
        public static void CheckSfaPlanningResult(object nativeResult,object scope) {SfaPlanningGuard.CheckResult(nativeResult,scope);}
        public static void CompleteSfaPlanning(object scope) {SfaPlanningGuard.Complete(scope);}
        public static void EndSfaPlanning(object scope) {SfaPlanningGuard.End(scope);}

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
            IVehicle vehicle=SessionProperty(session,"Vehicle") as IVehicle;
            string value=vehicle==null?null:vehicle.VIN17;
            if(String.IsNullOrEmpty(value)) throw new InvalidOperationException("无法读取当前车辆。");
            return value;
        }

        private static CancellationToken SessionCancellation(object session)
        {
            object value=SessionProperty(session,"CancellationToken");
            if(!(value is CancellationToken)) throw new InvalidOperationException("无法读取当前认证会话。");
            return (CancellationToken)value;
        }

        private static object SessionProperty(object session,string name)
        {
            if(session==null) throw new InvalidOperationException("无法匹配认证请求。");
            PropertyInfo property=null;
            for(Type type=session.GetType();type!=null && property==null;type=type.BaseType)
                property=type.GetProperty(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
            return property==null?null:property.GetValue(session,null);
        }

        internal static CaptureOutcome Collect(AuthRequest request,CaptureStore store,Func<string,PreparedReply> prepare,CaptureHandler capture)
        {
            if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
                throw new InvalidOperationException("请先完成当前认证操作。");
            try {
                CaptureOutcome outcome=capture(request,store,prepare);
                if(outcome!=null && outcome.Action==CaptureAction.TimedOut) throw new TimeoutException("等待认证回复超时。");
                if(outcome==null || outcome.Action!=CaptureAction.Saved) throw new OperationCanceledException("认证已取消。");
                return outcome;
            }
            finally { Interlocked.Exchange(ref active, 0); }
        }

        internal static CaptureOutcome Show(AuthRequest request, CaptureStore store,Func<string,PreparedReply> prepare)
        {
            return Show(request,store,prepare,CancellationToken.None);
        }

        internal static CaptureOutcome Show(AuthRequest request,CaptureStore store,Func<string,PreparedReply> prepare,CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Application app = Application.Current;
            if (app != null && !app.Dispatcher.HasShutdownStarted)
            {
                Func<CaptureOutcome> show = delegate {
                    AuthWindow window = new AuthWindow(request, store,prepare,cancellation);
                    if (app.MainWindow != null && app.MainWindow.IsVisible) window.Owner = app.MainWindow;
                    window.ShowDialog();
                    return window.Outcome;
                };
                return app.Dispatcher.CheckAccess() ? show() : app.Dispatcher.Invoke(show);
            }

            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                AuthWindow window = new AuthWindow(request, store,prepare,cancellation);
                window.ShowDialog();
                return window.Outcome;
            }
            CaptureOutcome outcome = null;
            Exception failure = null;
            Thread ui = new Thread(delegate() {
                try { AuthWindow window = new AuthWindow(request, store,prepare,cancellation); window.ShowDialog(); outcome = window.Outcome; }
                catch (Exception error) { failure = error; }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();
            if (failure != null) throw new InvalidOperationException("无法打开认证窗口。", failure);
            return outcome;
        }
    }
}
