using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using BMW.ISPI.TRIC.ISTA.Contracts.Enums;
using BMW.ISPI.TRIC.ISTA.Contracts.Implementations.Sec4Diag;
using BMW.ISPI.TRIC.ISTA.Contracts.Interfaces.Sec4Diag;
using BMW.Rheingold.CoreFramework;
using BMW.Rheingold.CoreFramework.Contracts;
using BMW.Rheingold.CoreFramework.Contracts.FASTA;
using BMW.Rheingold.CoreFramework.Contracts.Programming;
using BMW.Rheingold.CoreFramework.Contracts.Vehicle;
using BMW.Rheingold.CoreFramework.DatabaseProvider;
using BMW.Rheingold.CoreFramework.Sec4Diag;
using BMW.Rheingold.InfoProvider;
using BMW.Rheingold.InfoProvider.Sec4Diag.Models;
using Org.BouncyCastle.Asn1.Sec;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using RheingoldPsdzWebApi.Adapter.Contracts.Model;
using RheingoldPsdzWebApi.Adapter.Contracts.Model.Ecu;
using RheingoldPsdzWebApi.Adapter.Contracts.Model.Sfa;
using RheingoldPsdzWebApi.Adapter.Contracts.Services;

internal static class OfflineNativeExecutionTests
{
    private const string Vin = "WBA11AA0000000001";
    private static int count;

    private static void Check(bool cond, string label)
    {
        if (!cond) throw new Exception("Assertion failed: " + label);
        count++;
        Console.WriteLine("PASS " + label);
    }

    private static void SetField(object target, string fieldName, object value)
    {
        for (Type t = target.GetType(); t != null; t = t.BaseType) {
            FieldInfo f = t.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (f != null) { f.SetValue(target, value); return; }
        }
        throw new InvalidOperationException("Missing field " + fieldName + " on " + target.GetType().FullName);
    }

    private static object GetField(object target, string fieldName)
    {
        for (Type t = target.GetType(); t != null; t = t.BaseType) {
            FieldInfo f = t.GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (f != null) return f.GetValue(target);
        }
        throw new InvalidOperationException("Missing field " + fieldName + " on " + target.GetType().FullName);
    }

    private static object GetProp(object target, string propName)
    {
        for (Type t = target.GetType(); t != null; t = t.BaseType) {
            PropertyInfo p = t.GetProperty(propName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (p != null) return p.GetValue(target, null);
        }
        throw new InvalidOperationException("Missing property " + propName + " on " + target.GetType().FullName);
    }

    private static void SetStaticField(Type type, string fieldName, object value)
    {
        FieldInfo f = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (f == null) throw new InvalidOperationException("Missing static field " + fieldName + " on " + type.FullName);
        f.SetValue(null, value);
    }

    private static object Invoke(object target, string methodName, params object[] args)
    {
        Type[] types = args == null ? Type.EmptyTypes : args.Select(a => a == null ? typeof(object) : a.GetType()).ToArray();
        MethodInfo m = null;
        for (Type t = target.GetType(); t != null && m == null; t = t.BaseType) {
            MethodInfo[] candidates = t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(x => x.Name == methodName && x.GetParameters().Length == (args == null ? 0 : args.Length)).ToArray();
            if (candidates.Length == 1) { m = candidates[0]; break; }
            foreach (MethodInfo c in candidates) {
                var ps = c.GetParameters();
                bool match = true;
                for (int i = 0; i < ps.Length; i++) {
                    if (args[i] != null && !ps[i].ParameterType.IsInstanceOfType(args[i])) { match = false; break; }
                }
                if (match) { m = c; break; }
            }
        }
        if (m == null) throw new MissingMethodException(target.GetType().FullName, methodName);
        try { return m.Invoke(target, args); }
        catch (TargetInvocationException tie) { if (tie.InnerException != null) throw new Exception("Invoke " + methodName + ": " + tie.InnerException.Message, tie.InnerException); throw; }
    }

    private static void SetConfig(string key, string value)
    {
        FieldInfo mapField = typeof(ConfigSettings).GetField("currentConfigValues", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        IDictionary map = (IDictionary)mapField.GetValue(null);
        Type cvType = typeof(ConfigSettings).Assembly.GetType("BMW.Rheingold.CoreFramework.ConfigValue");
        object cv = Activator.CreateInstance(cvType, new object[] { value, "OfflineTest" });
        map[key] = cv;
    }

    private static AsymmetricCipherKeyPair CreateEcKeyPair()
    {
        var curve = SecNamedCurves.GetByName("secp256r1");
        var domain = new ECDomainParameters(curve.Curve, curve.G, curve.N, curve.H, curve.GetSeed());
        var gen = new ECKeyPairGenerator();
        gen.Init(new ECKeyGenerationParameters(domain, new SecureRandom()));
        return gen.GenerateKeyPair();
    }

    private static Org.BouncyCastle.X509.X509Certificate CreateBcCert(string cn, AsymmetricCipherKeyPair kp)
    {
        var certGen = new X509V3CertificateGenerator();
        certGen.SetSerialNumber(BigInteger.ValueOf(123456789L));
        var name = new X509Name("CN=" + cn);
        certGen.SetIssuerDN(name);
        certGen.SetSubjectDN(name);
        certGen.SetNotBefore(DateTime.UtcNow.AddDays(-1));
        certGen.SetNotAfter(DateTime.UtcNow.AddYears(1));
        certGen.SetPublicKey(kp.Public);
        return certGen.Generate(new Asn1SignatureFactory("SHA256withECDSA", kp.Private));
    }

    private sealed class MockServiceLocator : IServiceLocator
    {
        private readonly Dictionary<Type, object> services = new Dictionary<Type, object>();
        public T GetService<T>() where T : class { return (T)services[typeof(T)]; }
        public bool TryGetService<T>(out T service) where T : class
        {
            object raw;
            if (services.TryGetValue(typeof(T), out raw)) { service = (T)raw; return true; }
            service = null;
            return false;
        }
        public void AddService<T>(T service) where T : class { services[typeof(T)] = service; }
        public void TryAddService<T>(T service) where T : class { if (!services.ContainsKey(typeof(T))) services[typeof(T)] = service; }
        public void RemoveService<T>() where T : class { services.Remove(typeof(T)); }
    }

    private sealed class InterfaceProxy<T> : System.Runtime.Remoting.Proxies.RealProxy where T : class
    {
        private readonly Func<string, object[], object[], object> handler;
        internal InterfaceProxy(Func<string, object[], object[], object> handler) : base(typeof(T))
        {
            this.handler = handler;
        }
        internal T Proxy { get { return (T)GetTransparentProxy(); } }
        public override System.Runtime.Remoting.Messaging.IMessage Invoke(System.Runtime.Remoting.Messaging.IMessage msg)
        {
            var call = (System.Runtime.Remoting.Messaging.IMethodCallMessage)msg;
            if (call.MethodName == "GetType") return new System.Runtime.Remoting.Messaging.ReturnMessage(typeof(T), null, 0, call.LogicalCallContext, call);
            if (call.MethodName == "ToString") return new System.Runtime.Remoting.Messaging.ReturnMessage(typeof(T).Name + "Proxy", null, 0, call.LogicalCallContext, call);
            object[] args = call.Args;
            object result = handler(call.MethodName, call.InArgs, args);
            MethodInfo mi = call.MethodBase as MethodInfo;
            if (result == null && mi != null && mi.ReturnType != typeof(void) && mi.ReturnType.IsValueType)
                result = Activator.CreateInstance(mi.ReturnType);
            return new System.Runtime.Remoting.Messaging.ReturnMessage(result, args, args == null ? 0 : args.Length, call.LogicalCallContext, call);
        }
    }

    private static IVehicle CreateVehicleProxy()
    {
        return new InterfaceProxy<IVehicle>(delegate(string name, object[] inArgs, object[] args) {
            if (name == "get_VIN17") return Vin;
            return null;
        }).Proxy;
    }

    private static IVciDevice CreateVciProxy()
    {
        return new InterfaceProxy<IVciDevice>(delegate(string name, object[] inArgs, object[] args) {
            if (name == "get_VIN") return Vin;
            if (name == "get_VCIType") return VCIDeviceType.ICOM;
            return null;
        }).Proxy;
    }

    private static ISec4DiagHandler CreateSec4DiagHandler(AsymmetricCipherKeyPair kp, Org.BouncyCastle.X509.X509Certificate cert, Action<string> logCall)
    {
        ISec4DiagCertificates[] states = new ISec4DiagCertificates[2];
        return new InterfaceProxy<ISec4DiagHandler>(delegate(string name, object[] inArgs, object[] args) {
            logCall("H:" + name);
            if (name == "CheckIfEdiabasPublicKeyExists") return true;
            if (name == "GetPublicKeyFromEdiabas") return kp.Public;
            if (name == "set_EdiabasPublicKey") return null;
            if (name == "get_IstaKeyPair") return kp;
            if (name == "get_Service29KeyPair") return kp;
            if (name == "get_Sec4DiagCertificates") return states[0];
            if (name == "set_Sec4DiagCertificates") { states[0] = (ISec4DiagCertificates)inArgs[0]; return null; }
            if (name == "get_Sec4DiagCertificatesForPSdZInAos") return states[1];
            if (name == "set_Sec4DiagCertificatesForPSdZInAos") { states[1] = (ISec4DiagCertificates)inArgs[0]; logCall("set_Aos"); return null; }
            if (name == "BuildRequestModel") {
                logCall("BuildRequestModel");
                return new Sec4DiagRequestData {
                    Vin17 = (string)inArgs[0],
                    CertReqProfile = "crp_subCA_4ISTA",
                    PublicKey = Convert.ToBase64String(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public).GetDerEncoded())
                };
            }
            if (name == "BuildRequestModelForPSdZInAos") {
                logCall("BuildRequestModelForPSdZInAos");
                return new Sec4DiagRequestData {
                    Vin17 = (string)inArgs[0],
                    CertReqProfile = "crp_PERS_Workshop_4_CUST_Programming",
                    PublicKey = Convert.ToBase64String(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public).GetDerEncoded()),
                    ProofOfPossession = new ProofOfPossession { SignatureType = "ECDSA", Signature = "AQ==" }
                };
            }
            if (name == "SearchForCertificatesInWindowsStore") return Sec4DiagCertificateState.NotFound;
            if (name == "CreateS29CertificateInstallCertificatesAndWriteToFile") {
                logCall("CreateS29CertificateInstallCertificatesAndWriteToFile");
                var x2 = new X509Certificate2(cert.GetEncoded());
                states[0] = new Sec4DiagCertificates { S29Cert = x2, SubCaCert = x2, CaCert = x2, S29CertPSdZ = x2 };
                return null;
            }
            if (name == "CreateS29CertificateInstallCertificatesAndWriteToFileForAos") {
                logCall("CreateS29CertificateInstallCertificatesAndWriteToFileForAos");
                var x2 = new X509Certificate2(cert.GetEncoded());
                return new Sec4DiagCertificates { S29Cert = x2, SubCaCert = x2, CaCert = x2, S29CertPSdZ = x2 };
            }
            if (name == "GenerateS29ForPSdZ") {
                logCall("GenerateS29ForPSdZ");
                var x2 = new X509Certificate2(cert.GetEncoded());
                states[0] = new Sec4DiagCertificates { S29Cert = x2, SubCaCert = x2, CaCert = x2, S29CertPSdZ = x2 };
                return null;
            }
            if (name == "CertificatesAreFoundAndValid") return new BoolResultObject { Result = true };
            if (name == "get_RoleMaskAsInt") return 1;
            return null;
        }).Proxy;
    }

    private sealed class StopAction : IDisposable
    {
        private readonly Action action;
        internal StopAction(Action action) { this.action = action; }
        public void Dispose() { action(); }
    }

    private static IDisposable StartWatchResponder(string watchDir, Func<string, string> buildReply)
    {
        foreach (string existing in Directory.GetFiles(watchDir)) {
            try { File.Delete(existing); } catch (Exception) { }
        }
        var cts = new CancellationTokenSource();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Thread t = new Thread(delegate() {
            int idx = 0;
            while (!cts.IsCancellationRequested) {
                try {
                    foreach (string file in Directory.GetFiles(watchDir, "*.json")) {
                        string name = Path.GetFileName(file);
                        if (name.StartsWith("reply-", StringComparison.OrdinalIgnoreCase)) continue;
                        FileInfo fi = new FileInfo(file);
                        if (!fi.Exists || fi.Length == 0) continue;
                        string key = file + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                        if (!seen.Add(key)) continue;
                        string reqText = File.ReadAllText(file, Encoding.UTF8);
                        string replyPayload = buildReply(reqText);
                        if (replyPayload != null && replyPayload.StartsWith("__ZIP__:", StringComparison.Ordinal)) {
                            string json = replyPayload.Substring("__ZIP__:".Length);
                            string zipPath = Path.Combine(watchDir, "reply-" + (++idx) + ".zip");
                            using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create)) {
                                ZipArchiveEntry entry = zip.CreateEntry("token_response.json");
                                using (StreamWriter sw = new StreamWriter(entry.Open(), new UTF8Encoding(false))) {
                                    sw.Write(json);
                                }
                            }
                        } else if (replyPayload != null) {
                            File.WriteAllText(Path.Combine(watchDir, "reply-" + (++idx) + ".json"), replyPayload, new UTF8Encoding(false));
                        }
                    }
                }
                catch (Exception) { }
                Thread.Sleep(50);
            }
        });
        t.IsBackground = true;
        t.Start();
        return new StopAction(delegate { cts.Cancel(); t.Join(1000); cts.Dispose(); });
    }

    private static object CreateSession(Assembly progAsm, CancellationTokenSource cts)
    {
        Type psType = progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.ProgrammingSession", true);
        object session = FormatterServices.GetUninitializedObject(psType);
        Type ctxType = progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.PsdzContext", true);
        Type errType = progAsm.GetType("BMW.Rheingold.Programming.Errors.ErrorManager", true);

        SetField(session, "psdzContext", Activator.CreateInstance(ctxType));
        SetField(session, "cts", cts);
        Type dataType = psType.GetField("data", BindingFlags.Instance | BindingFlags.NonPublic).FieldType;
        object psData = FormatterServices.GetUninitializedObject(dataType);
        SetField(session, "data", psData);
        object errMgr = Activator.CreateInstance(errType, new object[] { null, false });
        SetField(session, "<ErrorManager>k__BackingField", errMgr);
        SetField(session, "<CalculationStartTime>k__BackingField", new DateTime(2026, 11, 26, 4, 0, 0));
        SetField(session, "lang", new List<string> { "en-GB" });

        FieldInfo vehField = dataType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => f.FieldType == typeof(IVehicle));
        IVehicle vehProxy = CreateVehicleProxy();
        if (vehField != null) vehField.SetValue(psData, vehProxy);
        object pp = FormatterServices.GetUninitializedObject(typeof(ProgrammingParam));
        FieldInfo ppVeh = typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => typeof(IVehicle).IsAssignableFrom(f.FieldType));
        if (ppVeh != null) ppVeh.SetValue(pp, vehProxy);
        var logicProxy = new InterfaceProxy<ILogic>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_IstaCaseId") return "TESTCASE01";
            return null;
        }).Proxy;
        FieldInfo ppLogic = typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => typeof(ILogic).IsAssignableFrom(f.FieldType));
        if (ppLogic != null) ppLogic.SetValue(pp, logicProxy);
        SetField(session, "programmingParam", pp);
        return session;
    }

    [STAThread]
    private static int Main(string[] args)
    {
        string istaBin = args.Length > 0 ? args[0] : @"E:\ISTA\TesterGUI\bin\Release";
        string distDir = args.Length > 1 ? args[1] : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\dist"));
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string simple = new AssemblyName(e.Name).Name + ".dll";
            string fromDist = Path.Combine(distDir, simple);
            if (File.Exists(fromDist)) return Assembly.LoadFrom(fromDist);
            string fromIsta = Path.Combine(istaBin, simple);
            if (File.Exists(fromIsta)) return Assembly.LoadFrom(fromIsta);
            string fromFx = Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), simple);
            if (File.Exists(fromFx)) return Assembly.LoadFrom(fromFx);
            return null;
        };
        try {
            return RunTests(istaBin, distDir);
        }
        catch (Exception ex) {
            for (Exception e = ex; e != null; e = e.InnerException) {
                Console.Error.WriteLine(e.GetType().FullName + ": " + e.Message);
                Console.Error.WriteLine(e.StackTrace);
            }
            return 1;
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static int RunTests(string istaBin, string distDir)
    {

        string root = Path.Combine(Path.GetTempPath(), "IstaOfflineNative-" + Guid.NewGuid().ToString("N"));
        string watchDir = Path.Combine(root, "watch");
        string sfaDir = Path.Combine(root, "sfa");
        string semDir = Path.Combine(root, "sem");
        Directory.CreateDirectory(watchDir);
        Directory.CreateDirectory(sfaDir);
        Directory.CreateDirectory(semDir);

        string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"BridgeMobility\IstaManualAuth\settings.json");
        bool hadSettings = File.Exists(settingsPath);
        byte[] oldSettings = hadSettings ? File.ReadAllBytes(settingsPath) : null;

        IServiceLocator originalLocator = ServiceLocator.Current;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, "{\"language\":\"zh-CN\",\"watchEnabled\":true,\"watchDirectory\":\"" +
                watchDir.Replace("\\", "\\\\") + "\",\"autoExportToWatch\":true,\"timeoutSeconds\":60}", new UTF8Encoding(false));

            SetConfig("BMW.Rheingold.Programming.Security.SFA.ManualRequestSavingPath", sfaDir);
            SetConfig("BMW.Rheingold.Programming.Security.SEM.FileRequestTokenPath", semDir);
            SetConfig("BMW.Rheingold.CoreFramework.Ediabas.Thumbprint.Ca", "CA_THUMB");
            SetConfig("BMW.Rheingold.CoreFramework.Ediabas.Thumbprint.SubCa", "SUBCA_THUMB");
            SetConfig("BMW.Rheingold.CoreFramework.IsOssModeActive", "false");

            Type licenseHelperType = typeof(ConfigSettings).Assembly.GetType("BMW.Rheingold.CoreFramework.LicenseHelper", true);
            FieldInfo dealerField = licenseHelperType.GetField("dealerInstance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (dealerField != null && dealerField.GetValue(null) == null) {
                object dealer = FormatterServices.GetUninitializedObject(dealerField.FieldType);
                FieldInfo ddf = dealerField.FieldType.GetField("dealerDataLogic", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                object ddl = FormatterServices.GetUninitializedObject(ddf.FieldType);
                SetField(ddl, "distributionPartnerNumber", "01");
                FieldInfo outletsF = ddf.FieldType.GetField("outlets", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Type outletType = typeof(Outlet);
                object outlet = FormatterServices.GetUninitializedObject(outletType);
                SetField(outlet, "outletNumberField", "01");
                IList outletsList = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(outletType));
                outletsList.Add(outlet);
                outletsF.SetValue(ddl, outletsList);
                FieldInfo brandsF = ddf.FieldType.GetField("dealerBrands", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (brandsF != null) {
                    Type dictType = typeof(Dictionary<,>).MakeGenericType(brandsF.FieldType.GetGenericArguments());
                    brandsF.SetValue(ddl, Activator.CreateInstance(dictType));
                }
                ddf.SetValue(dealer, ddl);
                dealerField.SetValue(null, dealer);
            }

            AsymmetricCipherKeyPair kp = CreateEcKeyPair();
            Org.BouncyCastle.X509.X509Certificate cert = CreateBcCert("BMW-Test-Offline", kp);
            string b64Cert = Convert.ToBase64String(cert.GetEncoded());

            List<string> callLog = new List<string>();
            ISec4DiagHandler secHandler = CreateSec4DiagHandler(kp, cert, s => callLog.Add(s));

            var locator = new MockServiceLocator();
            locator.AddService<ISec4DiagHandler>(secHandler);
            locator.AddService<IBackendCallsWatchDog>(new InterfaceProxy<IBackendCallsWatchDog>(delegate { return null; }).Proxy);
            locator.AddService<IFasta2Service>(new InterfaceProxy<IFasta2Service>(delegate { return null; }).Proxy);
            SetStaticField(typeof(ServiceLocator), "instance", locator);

            Assembly vcAsm = Assembly.LoadFrom(Path.Combine(distDir, "RheingoldVehicleCommunication.dll"));
            Type ecuType = vcAsm.GetType("BMW.Rheingold.VehicleCommunication.ECUKom", true);
            IVciDevice vci = CreateVciProxy();
            object ecu = FormatterServices.GetUninitializedObject(ecuType);
            SetField(ecu, "sec4DiagHandler", secHandler);

            // Tests 1 & 2: HandleS29Authentication + RequestCertificate (offline, no IstaLoginServiceClient)
            string secReply = "{\"vin17\":\"" + Vin + "\",\"certificate\":\"" + b64Cert + "\",\"certificateChain\":[\"" + b64Cert + "\",\"" + b64Cert + "\"]}";
            using (StartWatchResponder(watchDir, req => secReply)) {
                BoolResultObject s29Handle = (BoolResultObject)Invoke(ecu, "HandleS29Authentication", vci);
                Check(s29Handle.Result && callLog.Contains("BuildRequestModel") && callLog.Contains("CreateS29CertificateInstallCertificatesAndWriteToFile"),
                    "ECUKom.HandleS29Authentication succeeds offline without SEC4DIAG_Error_004 or IstaLoginServiceClient (res=" +
                    s29Handle.Result + ", err=" + s29Handle.ErrorCode + "/" + s29Handle.ErrorCodeInt + ":" + s29Handle.ErrorMessage + ", calls=" + String.Join(",", callLog.ToArray()) + ")");
            }
            using (StartWatchResponder(watchDir, req => secReply)) {
                var reqCert = (WebCallResponse<Sec4DiagResponseData>)Invoke(ecu, "RequestCertificate", vci, secHandler, null);
                Check(reqCert != null && reqCert.IsSuccessful && reqCert.Response != null && reqCert.Response.Certificate == b64Cert &&
                    callLog.Contains("CreateS29CertificateInstallCertificatesAndWriteToFileForAos"),
                    "ECUKom.RequestCertificate succeeds offline and builds AOS S29 certificates");
            }

            // Test 3: ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz (AOS mode)
            Assembly progAsm = Assembly.LoadFrom(Path.Combine(distDir, "RheingoldProgramming.dll"));
            byte[] registeredChain = null;
            byte[] registeredKey = null;
            var secDiagSvc = new InterfaceProxy<ISecureDiagnosticsService>(delegate(string m, object[] ia, object[] a) {
                if (m == "RegisterAuthService29Callback") {
                    registeredChain = (byte[])ia[0];
                    registeredKey = (byte[])ia[1];
                }
                return null;
            }).Proxy;
            var psdzConn = new InterfaceProxy<IPsdzConnection>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Id") return Guid.NewGuid();
                return null;
            }).Proxy;
            Type connMgrType = progAsm.GetType("BMW.Rheingold.Programming.ConnectionManager", true);
            object connMgr = FormatterServices.GetUninitializedObject(connMgrType);
            SetField(connMgr, "secureDiagnosticsService", secDiagSvc);
            SetField(connMgr, "<Vehicle>k__BackingField", CreateVehicleProxy());
            using (StartWatchResponder(watchDir, req => secReply)) {
                Invoke(connMgr, "RegisterCallbackAndPassCertificatesToPsdz", psdzConn);
                Check((callLog.Contains("BuildRequestModelForPSdZInAos") || callLog.Contains("GenerateS29ForPSdZ")) &&
                    registeredChain != null && registeredChain.Length > 0 && registeredKey != null && registeredKey.Length > 0,
                    "ConnectionManager.RegisterCallbackAndPassCertificatesToPsdz registers offline S29 certificate chain (chain=" +
                    (registeredChain == null ? 0 : registeredChain.Length) + ", calls=" + String.Join(",", callLog.ToArray()) + ")");
            }

            // Prepare ProgrammingSession & Services for Tests 4..9
            var cts = new CancellationTokenSource();
            object progSession = CreateSession(progAsm, cts);
            IVehicle veh = (IVehicle)GetProp(progSession, "Vehicle");
            if (veh == null || veh.VIN17 != Vin) throw new Exception("ProgrammingSession.Vehicle setup failed");

            string ecuTokenReqJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
            string ecuTokenRepJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
            string newFeatReqJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"ReturnToken\":false,\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x100\"}]}]}";
            string newFeatRepJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[]}";
            string kdsErrRepJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":1,\"Detailed\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"StatusCode\":70}]}}";
            string sfaPkgReqJson = "{\"VIN17\":\"" + Vin + "\",\"Host\":\"TEST\",\"System\":\"ISTA\",\"RebuildToken\":false,\"MessageFormatVersion\":2,\"Date\":\"20261126000000Z\"}";
            string sfaPkgRepJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x100\",\"DiagnosisAddress\":\"\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
            string protReqJson = "{\"VIN17\":\"" + Vin + "\",\"Host\":\"TEST\",\"System\":\"ISTA\",\"MessageFormatVersion\":2,\"Date\":\"20261126000000Z\",\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x1000\"}]}]}";
            string protRepJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1000\",\"DiagnosisAddress\":\"\",\"TokenId\":\"7\",\"TokenRaw\":\"0xCC\",\"SigningCert\":\"0xDD\"}]}";

            Type tokGenType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeTokenGenerator", true);
            object tokGen = FormatterServices.GetUninitializedObject(tokGenType);
            SetField(tokGen, "session", progSession);
            var sfaMock = new InterfaceProxy<ISecureFeatureActivationService>(delegate(string m, object[] ia, object[] a) {
                if (m == "RequestDirectSecureTokensPackageOffline") {
                    File.WriteAllText((string)ia[0], ecuTokenReqJson, new UTF8Encoding(false));
                    return new IPsdzSecurityBackendRequestFailureCto[0];
                }
                if (m == "FetchCalculationOfSecureTokensOffline") {
                    var res = new PsdzFetchCalculationSecureTokensResultCto();
                    var tok = new InterfaceProxy<IPsdzSecureTokenEto>(delegate(string tm, object[] tia, object[] ta) {
                        if (tm == "get_TokenId") return "123";
                        return null;
                    }).Proxy;
                    res.SecureTokens = new List<IPsdzSecureTokenEto> { tok };
                    res.TokenOverallStatusEto = (PsdzTokenOverallStatusEtoEnum)10;
                    res.Failures = new List<IPsdzSecurityBackendRequestFailureCto>();
                    return res;
                }
                return null;
            }).Proxy;
            SetField(tokGen, "sfaService", sfaMock);

            var ecuId = new InterfaceProxy<IPsdzEcuIdentifier>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_BaseVariant") return "DME";
                if (m == "get_DiagAddrAsInt") return 0x12;
                return null;
            }).Proxy;

            // Test 4a: RetrieveSfaResponseFromServer SfaTokenDirect via .zip in watch folder
            string directReqPath = Path.Combine(root, "direct-req.json");
            File.WriteAllText(directReqPath, ecuTokenReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => "__ZIP__:" + ecuTokenRepJson)) {
                var resDirect = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", directReqPath, false, BackendServiceType.SfaTokenDirect);
                Check(resDirect.Result && resDirect.ResultObject == ecuTokenRepJson,
                    "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(SfaTokenDirect) auto-ingests .zip reply offline");
            }

            // Test 4b: SfaNewFeatureForVehicle (23)
            string nfReqPath = Path.Combine(root, "nf-req.json");
            File.WriteAllText(nfReqPath, newFeatReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => newFeatRepJson)) {
                var resNf = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", nfReqPath, false, BackendServiceType.SfaNewFeatureForVehicle);
                Check(resNf.Result && resNf.ResultObject == newFeatRepJson,
                    "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(SfaNewFeatureForVehicle) succeeds with ReturnToken=false");
            }

            // Test 4c: KdsToken StatusCode 70 mapping
            using (StartWatchResponder(watchDir, req => kdsErrRepJson)) {
                var resKds = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", directReqPath, true, BackendServiceType.SfaTokenDirect);
                Check(!resKds.Result, "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(isKdsToken=true) reaches native KDS StatusCode mapping cleanly");
            }

            // Test 4d & 5: Cancellation -> ConsumeDirectReplyAborted skips StartFullManualProcedure in GetSecureTokensForEcu
            var cancelCts = new CancellationTokenSource();
            SetField(progSession, "cts", cancelCts);
            using (StartWatchResponder(watchDir, req => { cancelCts.Cancel(); return null; })) {
                var cancelRes = (BoolResultObject<IList<IPsdzSecureTokenEto>>)Invoke(tokGen, "GetSecureTokensForEcu", ecuId, new List<long> { 1L }, false);
                Check(!cancelRes.Result && !Bridge.IstaManualAuth.EntryPoints.ConsumeDirectReplyAborted(progSession),
                    "GetSecureTokensForEcu propagates direct-reply cancellation without falling back to StartFullManualProcedure");
            }
            SetField(progSession, "cts", cts);

            // Test 5b: GetSecureTokensForEcu auto success (verifies null IList<string> fix)
            using (StartWatchResponder(watchDir, req => ecuTokenRepJson)) {
                var autoRes = (BoolResultObject<IList<IPsdzSecureTokenEto>>)Invoke(tokGen, "GetSecureTokensForEcu", ecuId, new List<long> { 1L }, false);
                Check(autoRes.Result && autoRes.ResultObject != null && autoRes.ResultObject.Count == 1,
                    "GetSecureTokensForEcu auto success adds saved JSON without null IList<string> NullReferenceException (res=" +
                    autoRes.Result + ", err=" + autoRes.ErrorCode + ":" + autoRes.ErrorMessage + ")");
            }

            // Test 6 & 7: SfaService.IsSecureFeatureActivationServerOnline & TryRetrieveSecureTokensFromServer
            Type sfaSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.SfaService", true);
            object sfaSvc = FormatterServices.GetUninitializedObject(sfaSvcType);
            SetField(sfaSvc, "session", progSession);
            var online = (IBoolResultObject)Invoke(sfaSvc, "IsSecureFeatureActivationServerOnline");
            Check(online != null && online.Result, "SfaService.IsSecureFeatureActivationServerOnline returns true offline");

            string sfaReqPath = Path.Combine(root, "sfa-pkg-req.json");
            File.WriteAllText(sfaReqPath, sfaPkgReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => sfaPkgRepJson)) {
                var sfaPkgRes = (BoolResultObject<string>)Invoke(sfaSvc, "TryRetrieveSecureTokensFromServer", sfaReqPath);
                Check(sfaPkgRes.Result && !String.IsNullOrEmpty(sfaPkgRes.ResultObject) && File.Exists(sfaPkgRes.ResultObject),
                    "SfaService.TryRetrieveSecureTokensFromServer writes validated response JSON offline");
            }

            // Test 8: SecureEcuModeService.PostEcuProgrammingProtectionTokenRequest
            Type protSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.SecureEcuModeService", true);
            object protSvc = FormatterServices.GetUninitializedObject(protSvcType);
            SetField(protSvc, "_session", progSession);
            SetField(protSvc, "_tokenGenerator", tokGen);
            string protReqPath = Path.Combine(root, "prot-req.json");
            File.WriteAllText(protReqPath, protReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => protRepJson)) {
                var protRes = (IBoolResultObject<string>)Invoke(protSvc, "PostEcuProgrammingProtectionTokenRequest", protReqPath);
                Check(protRes.Result && !String.IsNullOrEmpty(protRes.ResultObject) && File.Exists(protRes.ResultObject),
                    "SecureEcuModeService.PostEcuProgrammingProtectionTokenRequest saves protection response JSON offline");
            }

            // Test 9: SecureECUModeManualManager.SaveRequestToFile + StartFullManualProcedure + ImportTokenResponseJson
            Type manualMgrType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureECUMode.SecureECUModeManualManager", true);
            object manualMgr = FormatterServices.GetUninitializedObject(manualMgrType);
            var manualInteraction = new InterfaceProxy<IInteractionService>(delegate(string m, object[] ia, object[] a) {
                if (m == "RegisterQuestion") throw new Exception("ShowQuestionWindow must be skipped when AuthWindow already captured the reply");
                if (m == "Register" && ia != null && ia.Length > 0 && ia[0] != null) {
                    object model = ia[0];
                    PropertyInfo rightProp = model.GetType().GetProperty("AnswerRight");
                    if (rightProp != null) {
                        object ansRight = rightProp.GetValue(model, null);
                        PropertyInfo respProp = model.GetType().GetProperty("Response");
                        if (respProp != null && respProp.PropertyType != null) {
                            object resp = FormatterServices.GetUninitializedObject(respProp.PropertyType);
                            PropertyInfo ansProp = respProp.PropertyType.GetProperty("Answer");
                            if (ansProp != null) ansProp.SetValue(resp, ansRight, null);
                            respProp.SetValue(model, resp, null);
                        }
                    }
                }
                return null;
            }).Proxy;
            SetField(manualMgr, "interactionService", manualInteraction);
            SetField(manualMgr, "session", progSession);
            SetField(manualMgr, "lang", new List<string> { "en-GB" });
            string manualReqPath = Path.Combine(root, "TokenRequest_" + Vin + "_manual.json");
            File.WriteAllText(manualReqPath, ecuTokenReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => ecuTokenRepJson)) {
                object ans = Invoke(manualMgr, "StartFullManualProcedure", manualReqPath, Path.GetFileName(manualReqPath));
                bool retry = (bool)GetProp(ans, "ShouldRetryAutomatic");
                var paths = (IList<string>)GetProp(ans, "ResponseFilePaths");
                Check(ans != null && !retry && paths != null && paths.Count == 1 && File.ReadAllText(paths[0]) == ecuTokenRepJson,
                    "SecureECUModeManualManager.StartFullManualProcedure captures, skips question prompt, imports, and extracts reply offline");
                Bridge.IstaManualAuth.EntryPoints.ReleaseOwnedTokenReplyFile(paths[0]);
                Check(!File.Exists(paths[0]), "Token lease file removed cleanly after release");
            }

            // Suppress unused warning on GetField helper check
            Check(GetField(sfaSvc, "session") == progSession, "native session context remained consistent across all calls");

            Console.WriteLine("Passed " + count + " offline native execution checks.");
            return 0;
        }
        catch (Exception ex) {
            for (Exception e = ex; e != null; e = e.InnerException) {
                Console.Error.WriteLine(e.GetType().FullName + ": " + e.Message);
                Console.Error.WriteLine(e.StackTrace);
            }
            return 1;
        }
        finally {
            SetStaticField(typeof(ServiceLocator), "instance", originalLocator);
            try {
                if (hadSettings) File.WriteAllBytes(settingsPath, oldSettings);
                else if (File.Exists(settingsPath)) File.Delete(settingsPath);
            }
            catch (Exception) { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (Exception) { }
        }
    }
}
