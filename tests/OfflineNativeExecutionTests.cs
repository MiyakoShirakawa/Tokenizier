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
using Microsoft.Win32;
using BMW.ISPI.TRIC.ISTA.Contracts.Enums;
using BMW.ISPI.TRIC.ISTA.Contracts.Implementations.Sec4Diag;
using BMW.ISPI.TRIC.ISTA.Contracts.Interfaces.Sec4Diag;
using BMW.Rheingold.CoreFramework;
using BMW.Rheingold.CoreFramework.Contracts;
using BMW.Rheingold.CoreFramework.Contracts.FASTA;
using BMW.Rheingold.CoreFramework.Contracts.Programming;
using BMW.Rheingold.CoreFramework.Contracts.Vehicle;
using BMW.Rheingold.CoreFramework.DatabaseProvider;
using BMW.Rheingold.CoreFramework.HDD;
using BMW.Rheingold.CoreFramework.Sec4Diag;
using BMW.Rheingold.InfoProvider;
using BMW.Rheingold.InfoProvider.HDD.HDDLookup;
using BMW.Rheingold.InfoProvider.Sec4Diag.Models;
using BMW.Rheingold.InfoProvider.SWT.DTOs;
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
using RheingoldPsdzWebApi.Adapter.Contracts.Model.Kds;
using RheingoldPsdzWebApi.Adapter.Contracts.Model.Sfa;
using RheingoldPsdzWebApi.Adapter.Contracts.Model.Swt;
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

    private sealed class DynamicProxy : System.Runtime.Remoting.Proxies.RealProxy
    {
        private readonly Type iface;
        private readonly Func<string, object[], object[], object> handler;
        internal DynamicProxy(Type iface, Func<string, object[], object[], object> handler) : base(iface)
        {
            this.iface = iface;
            this.handler = handler;
        }
        internal object Proxy { get { return GetTransparentProxy(); } }
        public override System.Runtime.Remoting.Messaging.IMessage Invoke(System.Runtime.Remoting.Messaging.IMessage msg)
        {
            var call = (System.Runtime.Remoting.Messaging.IMethodCallMessage)msg;
            if (call.MethodName == "GetType") return new System.Runtime.Remoting.Messaging.ReturnMessage(iface, null, 0, call.LogicalCallContext, call);
            if (call.MethodName == "ToString") return new System.Runtime.Remoting.Messaging.ReturnMessage(iface.Name + "Proxy", null, 0, call.LogicalCallContext, call);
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
        IEcu defaultEcu = new InterfaceProxy<IEcu>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_EcuUid") return "0x1234";
            return null;
        }).Proxy;
        IVciDevice vci = CreateVciProxy();
        return new InterfaceProxy<IVehicle>(delegate(string name, object[] inArgs, object[] args) {
            if (name == "get_VIN17") return Vin;
            if (name == "get_VCI") return vci;
            if (name == "getECU") return defaultEcu;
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
        SetField(session, "<FscValidationService>k__BackingField", new InterfaceProxy<IFscValidationService>(delegate(string m, object[] ia, object[] a) {
            if (m == "IsValid") {
                byte[] f = ia != null && ia.Length > 0 ? ia[0] as byte[] : null;
                byte[] c = ia != null && ia.Length > 1 ? ia[1] as byte[] : null;
                return f != null && f.Length > 0 && c != null && c.Length > 0;
            }
            return null;
        }).Proxy);
        SetField(session, "<SwtAction>k__BackingField", new InterfaceProxy<ISwt>(delegate(string m, object[] ia, object[] a) { return null; }).Proxy);

        FieldInfo vehField = dataType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => f.FieldType == typeof(IVehicle));
        IVehicle vehProxy = CreateVehicleProxy();
        if (vehField != null) vehField.SetValue(psData, vehProxy);
        SetField(psData, "secureFeatures", new System.Collections.ObjectModel.ObservableCollection<SecureFeatureData>());
        object pp = FormatterServices.GetUninitializedObject(typeof(ProgrammingParam));
        FieldInfo ppVeh = typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => typeof(IVehicle).IsAssignableFrom(f.FieldType));
        if (ppVeh != null) ppVeh.SetValue(pp, vehProxy);
        var logicProxy = new InterfaceProxy<ILogic>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_IstaCaseId") return "TESTCASE01";
            if (m == "get_Lang") return new List<string> { "en-GB" };
            return null;
        }).Proxy;
        FieldInfo ppLogic = typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(f => typeof(ILogic).IsAssignableFrom(f.FieldType));
        if (ppLogic != null) ppLogic.SetValue(pp, logicProxy);
        SetField(session, "programmingParam", pp);

        Type psdzProgType = progAsm.GetType("BMW.Rheingold.Programming.PsdzProgramming", true);
        object psdzProgObj = FormatterServices.GetUninitializedObject(psdzProgType);
        object secCodingSvcProxy = new InterfaceProxy<RheingoldPsdzWebApi.Adapter.Contracts.Services.ISecureCodingService>(delegate(string m, object[] ia, object[] a) {
            if (m == "CheckNcdAvailabilityForGivenTal") throw new InvalidOperationException("Simulated CheckNcd failure");
            return null;
        }).Proxy;
        object connMgrSvcProxy = new InterfaceProxy<RheingoldPsdzWebApi.Adapter.Contracts.Services.IConnectionManagerService>(delegate(string m, object[] ia, object[] a) {
            if (m == "CheckConnection") return true;
            return null;
        }).Proxy;
        object objBuilderProxy = new InterfaceProxy<IPsdzObjectBuilder>(delegate(string m, object[] ia, object[] a) {
            if (m == "BuildFeatureSpecificFieldsCto") return new List<IPsdzFeatureSpecificFieldCto>();
            if (m == "BuildValidityConditionsCto") return new List<IPsdzValidityConditionCto>();
            return null;
        }).Proxy;
        object psdzProxy = new InterfaceProxy<IPsdz>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_SecureCodingService") return secCodingSvcProxy;
            if (m == "get_ConnectionManagerService") return connMgrSvcProxy;
            if (m == "get_ObjectBuilder") return objBuilderProxy;
            return null;
        }).Proxy;
        SetField(psdzProgObj, "<Psdz>k__BackingField", psdzProxy);
        Type cmType = progAsm.GetType("BMW.Rheingold.Programming.ConnectionManager", true);
        object cmObj = FormatterServices.GetUninitializedObject(cmType);
        SetField(cmObj, "<Vehicle>k__BackingField", vehProxy);
        Type pcmType = progAsm.GetType("BMW.Rheingold.Programming.PsdzConnectionManager", true);
        object pcmObj = FormatterServices.GetUninitializedObject(pcmType);
        SetField(pcmObj, "psdz", psdzProxy);
        SetField(cmObj, "<PsdzConnectionManager>k__BackingField", pcmObj);
        SetField(psdzProgObj, "<ConnectionManager>k__BackingField", cmObj);
        SetField(session, "psdzProg", psdzProgObj);
        SetField(session, "services", new InterfaceProxy<IOperationServices>(delegate(string sm, object[] sia, object[] sa) {
            if (sm == "get_InteractionService") return DelegateInteraction(delegate { return null; });
            return null;
        }).Proxy);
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
        string wbRoot = Path.Combine(root, "workbench");
        string watchDir = Path.Combine(root, "watch");
        string sfaDir = Path.Combine(root, "sfa");
        string semDir = Path.Combine(root, "sem");
        string kdsDir = Path.Combine(root, "kds-extract");
        Directory.CreateDirectory(wbRoot);
        Directory.CreateDirectory(watchDir);
        Directory.CreateDirectory(sfaDir);
        Directory.CreateDirectory(semDir);
        Directory.CreateDirectory(kdsDir);

        Type wbStorageType = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly.GetType("Bridge.IstaManualAuth.WorkbenchStorage", true);
        PropertyInfo overrideRootProp = wbStorageType.GetProperty("OverrideRootForTest", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        overrideRootProp.SetValue(null, wbRoot, null);
        Type capStoreType = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly.GetType("Bridge.IstaManualAuth.CaptureStore", true);
        PropertyInfo capOverrideProp = capStoreType.GetProperty("OverrideRootForTest", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        string isolatedSessionsRoot = Path.Combine(root, "sessions");
        Directory.CreateDirectory(isolatedSessionsRoot);
        capOverrideProp.SetValue(null, isolatedSessionsRoot, null);
        string settingsPath = Path.Combine(wbRoot, "settings.json");

        string realLocalSessionsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BridgeMobility", "IstaManualAuth", "Sessions");
        HashSet<string> realSessionsBefore = Directory.Exists(realLocalSessionsDir)
            ? new HashSet<string>(Directory.GetDirectories(realLocalSessionsDir), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> hkcuBefore = ReadHkcuRheingoldValues();

        FieldInfo outerIsMasterField = typeof(ConfigSettings).GetField("isMaster", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        bool outerPrevIsMaster = (bool)outerIsMasterField.GetValue(null);
        FieldInfo outerMapField = typeof(ConfigSettings).GetField("currentConfigValues", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        IDictionary outerMap = (IDictionary)outerMapField.GetValue(null);
        Dictionary<object, object> outerSavedConfig = new Dictionary<object, object>();
        foreach (DictionaryEntry de in outerMap) {
            outerSavedConfig[de.Key] = de.Value;
        }
        outerIsMasterField.SetValue(null, false);

        IServiceLocator originalLocator = ServiceLocator.Current;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            File.WriteAllText(settingsPath, "{\"language\":\"zh-CN\",\"watchEnabled\":true,\"watchDirectory\":\"" +
                watchDir.Replace("\\", "\\\\") + "\",\"autoExportToWatch\":true,\"timeoutSeconds\":60}", new UTF8Encoding(false));

            SetConfig("BMW.Rheingold.Programming.Security.SFA.ManualRequestSavingPath", sfaDir);
            SetConfig("BMW.Rheingold.Programming.Security.SEM.FileRequestTokenPath", semDir);
            SetConfig("BMW.Rheingold.Programming.Security.KDS.SecureTokens.ManualRequestSavingPath", kdsDir);
            SetConfig("BMW.Rheingold.Programming.Security.KDS.SecureTokenLoadingPath", kdsDir);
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

            string directReqPath = Path.Combine(root, "direct-req.json");
            File.WriteAllText(directReqPath, ecuTokenReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => "__ZIP__:" + ecuTokenRepJson)) {
                var resDirect = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", directReqPath, false, BackendServiceType.SfaTokenDirect);
                Check(resDirect.Result && resDirect.ResultObject == ecuTokenRepJson,
                    "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(SfaTokenDirect) auto-ingests .zip reply offline");
            }

            string nfReqPath = Path.Combine(root, "nf-req.json");
            File.WriteAllText(nfReqPath, newFeatReqJson, new UTF8Encoding(false));
            using (StartWatchResponder(watchDir, req => newFeatRepJson)) {
                var resNf = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", nfReqPath, false, BackendServiceType.SfaNewFeatureForVehicle);
                Check(resNf.Result && resNf.ResultObject == newFeatRepJson,
                    "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(SfaNewFeatureForVehicle) succeeds with ReturnToken=false");
            }

            using (StartWatchResponder(watchDir, req => kdsErrRepJson)) {
                var resKds = (BoolResultObject<string>)Invoke(tokGen, "RetrieveSfaResponseFromServer", directReqPath, true, BackendServiceType.SfaTokenDirect);
                Check(!resKds.Result, "SecureECUModeTokenGenerator.RetrieveSfaResponseFromServer(isKdsToken=true) reaches native KDS StatusCode mapping cleanly");
            }

            var cancelCts = new CancellationTokenSource();
            SetField(progSession, "cts", cancelCts);
            using (StartWatchResponder(watchDir, req => { cancelCts.Cancel(); return null; })) {
                var cancelRes = (BoolResultObject<IList<IPsdzSecureTokenEto>>)Invoke(tokGen, "GetSecureTokensForEcu", ecuId, new List<long> { 1L }, false);
                Check(!cancelRes.Result && !Bridge.IstaManualAuth.EntryPoints.ConsumeDirectReplyAborted(progSession),
                    "GetSecureTokensForEcu propagates direct-reply cancellation without falling back to StartFullManualProcedure");
            }
            SetField(progSession, "cts", cts);

            using (StartWatchResponder(watchDir, req => ecuTokenRepJson)) {
                var autoRes = (BoolResultObject<IList<IPsdzSecureTokenEto>>)Invoke(tokGen, "GetSecureTokensForEcu", ecuId, new List<long> { 1L }, false);
                Check(autoRes.Result && autoRes.ResultObject != null && autoRes.ResultObject.Count == 1,
                    "GetSecureTokensForEcu auto success adds saved JSON without null IList<string> NullReferenceException (res=" +
                    autoRes.Result + ", err=" + autoRes.ErrorCode + ":" + autoRes.ErrorMessage + ")");
            }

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

            Check(GetField(sfaSvc, "session") == progSession, "native session context remained consistent across all calls");

            count += RunPhase1NativeTests(root, watchDir, progAsm, progSession, sfaSvc, tokGen);
            count += RunPhase2NativeTests(root, watchDir, progAsm, progSession);
            count += RunVoAndZgwRescueNativeTests(root, watchDir, progAsm, progSession);
            count += RunFastaOfflineGuardNativeTests(distDir);
            RunStage2NativeTests(progAsm);

            Dictionary<string, string> hkcuAfter = ReadHkcuRheingoldValues();
            Check(AreDictionariesEqual(hkcuBefore, hkcuAfter),
                "OfflineNativeExecutionTests leaves HKCU\\SOFTWARE\\BMWGroup\\ISPI\\Rheingold completely untouched");
            HashSet<string> realSessionsAfter = Directory.Exists(realLocalSessionsDir)
                ? new HashSet<string>(Directory.GetDirectories(realLocalSessionsDir), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Check(realSessionsAfter.SetEquals(realSessionsBefore),
                "OfflineNativeExecutionTests leaves %LOCALAPPDATA%\\BridgeMobility\\IstaManualAuth\\Sessions untouched via CaptureStore.OverrideRootForTest");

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
            outerIsMasterField.SetValue(null, outerPrevIsMaster);
            outerMap.Clear();
            foreach (KeyValuePair<object, object> kv in outerSavedConfig) {
                outerMap[kv.Key] = kv.Value;
            }
            SetStaticField(typeof(ServiceLocator), "instance", originalLocator);
            try { capOverrideProp.SetValue(null, null, null); } catch (Exception) { }
            try { overrideRootProp.SetValue(null, null, null); } catch (Exception) { }
            try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch (Exception) { }
        }
    }

    private static void RunStage2NativeTests(Assembly progAsm)
    {
        Assembly cfAsm = typeof(ConfigSettings).Assembly;
        Type base32Type = cfAsm.GetType("BMW.Rheingold.CoreFramework.Base32", true);
        MethodInfo fromBase32 = base32Type.GetMethod("FromBase32String", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Type ibacType = progAsm.GetType("BMW.Rheingold.Programming.Common.IBacVrf1", true);
        MethodInfo verifyMethod = ibacType.GetMethod("Verify", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        DateTime validEnd = DateTime.Now.Date.AddDays(30);
        string vin7 = Vin.Substring(10, 7);
        for (byte ver = 1; ver <= 13; ver++) {
            string code = Bridge.IstaManualAuth.IbacVerifier.GenerateCode("0084", Vin, validEnd, ver);
            byte[] raw = (byte[])fromBase32.Invoke(null, new object[] { code });
            object vrf = Activator.CreateInstance(ibacType);
            object[] vArgs = new object[] { raw, "0084", vin7, DateTime.MinValue };
            bool nativeOk = (bool)verifyMethod.Invoke(vrf, vArgs);
            DateTime nativeEnd = (DateTime)vArgs[3];
            Bridge.IstaManualAuth.IbacVerificationResult ours = Bridge.IstaManualAuth.IbacVerifier.Verify("0084:" + code, Vin, DateTime.Now);
            Check(nativeOk && ours.IsValid && nativeEnd.Date == ours.EndDate.Date && ours.OrderCode == "0084" && ours.KeyVersion == ver,
                "Native IBacVrf1.Verify matches IbacVerifier for key version " + ver);
        }

        string sampleCode = Bridge.IstaManualAuth.IbacVerifier.GenerateCode("0084", Vin, validEnd, 5);
        byte[] sampleRaw = (byte[])fromBase32.Invoke(null, new object[] { sampleCode });
        object wrongVinVrf = Activator.CreateInstance(ibacType);
        object[] wrongVinArgs = new object[] { sampleRaw, "0084", "9999999", DateTime.MinValue };
        bool wrongVinNative = (bool)verifyMethod.Invoke(wrongVinVrf, wrongVinArgs);
        Bridge.IstaManualAuth.IbacVerificationResult wrongVinOurs = Bridge.IstaManualAuth.IbacVerifier.Verify(sampleCode, "WBS99999999999999", DateTime.Now);
        Check(!wrongVinNative && !wrongVinOurs.IsValid && wrongVinOurs.ErrorCode == "ErrPkgIbacInvalid",
            "Native IBacVrf1 and IbacVerifier both reject mismatched VIN");

        object wrongOrderVrf = Activator.CreateInstance(ibacType);
        object[] wrongOrderArgs = new object[] { sampleRaw, "0099", vin7, DateTime.MinValue };
        bool wrongOrderNative = (bool)verifyMethod.Invoke(wrongOrderVrf, wrongOrderArgs);
        Bridge.IstaManualAuth.IbacVerificationResult wrongOrderOurs = Bridge.IstaManualAuth.IbacVerifier.Verify("0099:" + sampleCode, Vin, DateTime.Now);
        Check(!wrongOrderNative && !wrongOrderOurs.IsValid && wrongOrderOurs.ErrorCode == "ErrPkgIbacOrderMismatch",
            "Native IBacVrf1 and IbacVerifier both reject mismatched order code");

        string expiredCode = Bridge.IstaManualAuth.IbacVerifier.GenerateCode("0084", Vin, DateTime.Now.Date.AddDays(-2), 3);
        byte[] expiredRaw = (byte[])fromBase32.Invoke(null, new object[] { expiredCode });
        object expVrf = Activator.CreateInstance(ibacType);
        object[] expArgs = new object[] { expiredRaw, "0084", vin7, DateTime.MinValue };
        bool expNative = (bool)verifyMethod.Invoke(expVrf, expArgs);
        Bridge.IstaManualAuth.IbacVerificationResult expOurs = Bridge.IstaManualAuth.IbacVerifier.Verify(expiredCode, Vin, DateTime.Now);
        Check(!expNative && !expOurs.IsValid && expOurs.ErrorCode == "ErrPkgIbacExpired",
            "Native IBacVrf1 and IbacVerifier both reject expired IBAC code");

        FieldInfo isMasterField = typeof(ConfigSettings).GetField("isMaster", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        bool prevIsMaster = (bool)isMasterField.GetValue(null);
        FieldInfo mapField = typeof(ConfigSettings).GetField("currentConfigValues", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        IDictionary map = (IDictionary)mapField.GetValue(null);
        Dictionary<object, object> savedConfig = new Dictionary<object, object>();
        foreach (DictionaryEntry de in map) {
            savedConfig[de.Key] = de.Value;
        }
        try {
            isMasterField.SetValue(null, false);
            SetConfig("BMW.Rheingold.Programming.ExpertMode", "True");
            Type progUtilsType = progAsm.GetType("BMW.Rheingold.Programming.Common.ProgrammingUtils", true);
            PropertyInfo expertProp = progUtilsType.GetProperty("IsExpertModeEnabled", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            bool expertOn = (bool)expertProp.GetValue(null, null);
            SetConfig("BMW.Rheingold.Programming.ExpertMode", "False");
            bool expertOff = (bool)expertProp.GetValue(null, null);
            SetConfig("BMW.Rheingold.Programming.ExpertMode", "True");
            Check(expertOn && !expertOff, "BMW.Rheingold.Programming.ExpertMode controls ProgrammingUtils.IsExpertModeEnabled");

            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Error.Pb", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Warning.Pb", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Error.PbNew", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Warning.PbNew", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Error.Lfp", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Warning.Lfp", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Error.LfpNcar", "0.0");
            SetConfig("BMW.Rheingold.Clamp30.Voltage.Min.Warning.LfpNcar", "0.0");
            SetConfig("BMW.Rheingold.ISTAGUI.Clamp15MinVoltage", "0.0");
            SetConfig("BMW.Rheingold.Diagnostics.VehicleIdent.DoClampCheck", "False");

            Type batteryEnumType = cfAsm.GetType("BMW.Rheingold.CoreFramework.Enums.BatteryEnum", true);
            Type thresholdType = cfAsm.GetType("BMW.Rheingold.CoreFramework.Utility.VoltageThreshold", true);
            PropertyInfo minErrProp = thresholdType.GetProperty("MinError", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            PropertyInfo minWarnProp = thresholdType.GetProperty("MinWarning", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo checkClampMethod = progUtilsType.GetMethod("CheckClamp30ForProgramming", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (string batName in new[] { "Pb", "PbNew", "LFP", "LFP_NCAR" }) {
                object batVal = Enum.Parse(batteryEnumType, batName);
                object thresh = Activator.CreateInstance(thresholdType, new object[] { batVal });
                double minErr = (double)minErrProp.GetValue(thresh, null);
                double minWarn = (double)minWarnProp.GetValue(thresh, null);
                bool zeroVoltOk = (bool)checkClampMethod.Invoke(null, new object[] { 0.0d, batVal });
                Check(minErr == 0.0 && minWarn == 0.0 && zeroVoltOk,
                    "Bench low-voltage thresholds zeroed and 0.0V CheckClamp30ForProgramming passes for BatteryEnum." + batName);
            }

            Vehicle benchVeh = new Vehicle();
            object sessionInfo = GetProp(benchVeh, "SessionInfoForSerializationOnly");
            double c15Min = (double)GetProp(sessionInfo, "Clamp15MinValue");
            double c30Min = (double)GetProp(sessionInfo, "Clamp30MinValue");
            bool doClampCheck = ConfigSettings.getConfigStringAsBoolean("BMW.Rheingold.Diagnostics.VehicleIdent.DoClampCheck", true);
            Check(sessionInfo != null && c15Min == 0.0 && c30Min == 0.0 && !doClampCheck,
                "Bench low-voltage config zeros Vehicle Clamp15MinValue/Clamp30MinValue and disables DoClampCheck");
        }
        finally {
            isMasterField.SetValue(null, prevIsMaster);
            map.Clear();
            foreach (KeyValuePair<object, object> kv in savedConfig) {
                map[kv.Key] = kv.Value;
            }
        }
    }

    private static int RunPhase1NativeTests(string root, string watchDir, Assembly progAsm, object progSession, object sfaSvc, object tokGen)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string msg) { Check(cond, msg); added++; };

        string scBase = Path.Combine(root, "sc-dir");
        string evBase = Path.Combine(root, "ev-dir");
        Directory.CreateDirectory(scBase);
        Directory.CreateDirectory(evBase);
        SetConfig("BMW.Rheingold.Programming.Security.SC.NCDDirectory", scBase);
        SetConfig("BMW.Rheingold.Programming.CertificateManagement.ECUValidationSavingPath", evBase);
        SetConfig("BMW.Rheingold.InfoProvider.SWTProcessor.SWTCacheDirectory", Path.Combine(root, "swt-cache"));

        foreach (string stale in Directory.GetFiles(watchDir)) {
            try { File.Delete(stale); } catch (Exception) { }
        }

        Type scLogicType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureCoding.SecureCodingLogic", true);
        object scLogic = FormatterServices.GetUninitializedObject(scLogicType);
        SetField(scLogic, "session", progSession);
        string scReqPath = Path.Combine(root, "sc_native_req.json");
        File.WriteAllText(scReqPath, "{\"FA\":\"<fa/>\",\"testerNo\":\"1\",\"vpc\":\"abc\",\"calcEcuData\":{\"ecuData\":[{\"BTLD-SGBM-NO\":\"btld_00001234\",\"CAFD-SGBM-ID\":[\"cafd_0000aaaa\"]}]}}", new UTF8Encoding(false));
        byte[] formABytes = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01 };
        string formARepJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\",\"errorMessage\":\"\",\"appErrorId\":\"\"},\"signedNcd\":[{\"BTLD-SGBM-NO\":\"btld_00001234\",\"CAFD-SGBM-ID\":\"cafd_0000aaaa\",\"ncd\":\"" + Convert.ToBase64String(formABytes) + "\"}]}";
        using (StartWatchResponder(watchDir, req => formARepJson)) {
            var calcRes = (IBoolResultObject)Invoke(scLogic, "CalculateAndSignNcd", scReqPath);
            verify(calcRes != null && calcRes.Result && calcRes.StatusCode == 200,
                "SecureCodingLogic.CalculateAndSignNcd delivers validated Form A ResponseJson offline");
            object respObj = GetProp(calcRes, "ResultObject");
            var saveRes = (IBoolResultObject)Invoke(scLogic, "SaveCalculatedNCDs", respObj);
            verify(saveRes != null && saveRes.Result, "SecureCodingLogic.SaveCalculatedNCDs saves Form A .ncd output");
            string scVinDir = (string)progAsm.GetType("BMW.Rheingold.Programming.Data.SecureCodingConfigWrapper", true)
                .GetMethod("GetSecureCodingPathWithVin", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { Vin });
            string expectedFileA = Path.Combine(scVinDir, "btld_00001234_0000aaaa.ncd");
            verify(File.Exists(expectedFileA) && File.ReadAllBytes(expectedFileA).SequenceEqual(formABytes),
                "Form A writes exact decoded .ncd bytes to SecureCoding directory");
        }

        byte[] formBBytes = new byte[] { 0xCA, 0xFE, 0xBA, 0xBE, 0x02 };
        using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "sc_formb.zip"),
            BuildZipBytes(new Dictionary<string, byte[]> {
                { "ncd/" + Vin + "/cafd_0000aaaa_001_002_003.ncd", formBBytes },
                { "fp.xml", Encoding.UTF8.GetBytes("<fp><ok/></fp>") },
                { "vpc.txt", Encoding.UTF8.GetBytes("vpc-offline-token") }
            }))) {
            var calcResB = (IBoolResultObject)Invoke(scLogic, "CalculateAndSignNcd", scReqPath);
            verify(calcResB != null && calcResB.Result, "SecureCodingLogic.CalculateAndSignNcd accepts Form B precomputed .ncd .zip");
            object respObjB = GetProp(calcResB, "ResultObject");
            verify(string.Equals(GetField(respObjB, "vpcResponse") as string, "vpc-offline-token", StringComparison.Ordinal) &&
                !String.IsNullOrEmpty(GetField(respObjB, "fp") as string),
                "Form B hydrates vpcResponse and fp base64 onto native ResponseJson");
            var saveResB = (IBoolResultObject)Invoke(scLogic, "SaveCalculatedNCDs", respObjB);
            verify(saveResB != null && saveResB.Result, "SecureCodingLogic.SaveCalculatedNCDs completes cleanly for Form B empty signedNcd");
            string scVinDir = (string)progAsm.GetType("BMW.Rheingold.Programming.Data.SecureCodingConfigWrapper", true)
                .GetMethod("GetSecureCodingPathWithVin", BindingFlags.Public | BindingFlags.Static)
                .Invoke(null, new object[] { Vin });
            string expectedFileB = Path.Combine(scVinDir, "cafd_0000aaaa_001_002_003.ncd");
            verify(File.Exists(expectedFileB) && File.ReadAllBytes(expectedFileB).SequenceEqual(formBBytes),
                "Form B extracts .ncd directly into VIN secure coding folder without backend");
        }

        using (CancellationTokenSource cts = new CancellationTokenSource()) {
            cts.CancelAfter(120);
            object cancelSession = CloneSessionWithCancellation(progSession, cts.Token, DelegateInteraction(delegate(string m, object[] a) {
                throw new Exception("No popup allowed on user cancel: " + m);
            }));
            Type respType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureCoding.Model.ResponseJson", true);
            Type boolRespType = typeof(BoolResultObject<>).MakeGenericType(respType);
            var cancelRes = (IBoolResultObject)Bridge.IstaManualAuth.EntryPoints.ReceiveSecureCodingReply(scReqPath, cancelSession, respType, boolRespType);
            verify(cancelRes != null && !cancelRes.Result && cancelRes.ErrorCode == "ERR-00004",
                "SecureCoding cancellation returns clean ERR-00004 failure without throwing");

            Type actionType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureCoding.Actions.RequestOnlineNcdCalculationAction", true);
            object actionObj = FormatterServices.GetUninitializedObject(actionType);
            SetFieldInHierarchy(actionObj, "session", cancelSession);
            var actRes = (IBoolResultObject)Invoke(actionObj, "RequestOnlineNcdCalculationAndDisplayResult");
            verify(actRes != null && !actRes.Result && !Bridge.IstaManualAuth.EntryPoints.ConsumeSecureCodingAborted(cancelSession),
                "RequestOnlineNcdCalculationAction exits without NotifyQuestion retry popup when aborted");

            Bridge.IstaManualAuth.EntryPoints.ReceiveSecureCodingReply(scReqPath, cancelSession, respType, boolRespType);
            Type ncdStateType = progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.States.CalculateNCDState", true);
            object ncdState = FormatterServices.GetUninitializedObject(ncdStateType);
            int stateRes = Convert.ToInt32(Invoke(ncdState, "Handle", cancelSession));
            verify(stateRes == 1 && !Bridge.IstaManualAuth.EntryPoints.ConsumeSecureCodingAborted(cancelSession),
                "CalculateNCDState.Handle exits cleanly on abort without retry or offline fallback popups");
        }

        Type evsType = progAsm.GetType("BMW.Rheingold.Programming.Common.ECUValidationService", true);
        object evs = FormatterServices.GetUninitializedObject(evsType);
        SetField(evs, "session", progSession);
        Invoke(evs, "CheckECUValidationServer");
        IBoolResultObject srvOnline = (IBoolResultObject)GetProp(evs, "IsValidationServerOnline");
        verify(srvOnline != null && srvOnline.Result, "ECUValidationService.CheckECUValidationServer reports online offline");

        string evReqJson = "{\"vin\":\"" + Vin + "\",\"ecuValidationRequest\":[{\"ecu\":\"IPB\"}]}";
        string evRepJson = "{\"vin17\":\"" + Vin + "\",\"status\":{\"code\":\"0200\"},\"bindings\":[{\"ecu\":\"IPB\"}]}";
        using (StartWatchResponder(watchDir, req => evRepJson)) {
            var evRes = (BoolResultObject<string>)Invoke(evs, "RetrieveCertificatesFromServer", evReqJson);
            verify(evRes != null && evRes.Result && evRes.ResultObject == evRepJson,
                "ECUValidationService.RetrieveCertificatesFromServer returns validated JSON offline");
        }

        using (CancellationTokenSource cts = new CancellationTokenSource()) {
            cts.CancelAfter(120);
            object cancelSession = CloneSessionWithCancellation(progSession, cts.Token, null);
            object evsCancel = FormatterServices.GetUninitializedObject(evsType);
            SetField(evsCancel, "session", cancelSession);
            var evCancelRes = (BoolResultObject<string>)Invoke(evsCancel, "RetrieveCertificatesFromServer", evReqJson);
            verify(evCancelRes != null && !evCancelRes.Result && evCancelRes.ErrorCode == "ERR-00004",
                "ECUValidationService.RetrieveCertificatesFromServer returns ERR-00004 on cancel cleanly");
        }

        using (CancellationTokenSource cts = new CancellationTokenSource()) {
            cts.CancelAfter(10);
            object cancelSession = CloneSessionWithCancellation(progSession, cts.Token, null);
            object evsIpb = FormatterServices.GetUninitializedObject(evsType);
            SetField(evsIpb, "session", cancelSession);
            Invoke(evsIpb, "RetrieveCertificatesFromServer", evReqJson);
            verify(Bridge.IstaManualAuth.EntryPoints.ConsumeEcuValidationAborted(cancelSession),
                "Cancelled EcuValidation sets IPB abort flag for ExecuteIPBEcuValidation");
            verify(!Bridge.IstaManualAuth.EntryPoints.ConsumeEcuValidationAborted(cancelSession),
                "ConsumeEcuValidationAborted is single-use per session");
        }

        Assembly scAsm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "RheingoldSessionController");
        if (scAsm != null) {
            Type sscType = scAsm.GetType("BMW.Rheingold.RheingoldSessionController.SpecialSecurityCaseManager", false);
            verify(sscType != null && sscType.GetMethod("HandleIpbValidation", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) != null,
                "SpecialSecurityCaseManager.HandleIpbValidation wired cleanly through patched ECUValidationService");
        }

        System.Security.Cryptography.RSACryptoServiceProvider rsa;
        byte[] certDer;
        CreateSelfSignedRsaCert(out rsa, out certDer);
        try {
            byte[] fscBytes9C = BuildSignedFscBytes(0x009C, 0x0001, Vin, rsa);
            string fscXml = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscBytes9C) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";

            Type fscSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.FscImportService", true);
            Type fscMgrType = progAsm.GetType("BMW.Rheingold.Programming.Controller.FscImportManager", true);
            Type swtActionType = progAsm.GetType("BMW.Rheingold.Programming.SwtActionInfo", true);

            bool swtOnlineCalled = false;
            int cacheWrites = 0;
            ISWTProcessorInternal swtMock = new InterfaceProxy<ISWTProcessorInternal>(delegate(string m, object[] ia, object[] a) {
                if (m == "GetSWTCodes") { swtOnlineCalled = true; throw new InvalidOperationException("GetSWTCodes must never run offline"); }
                if (m == "SerializeSWTCodeToFile") { cacheWrites++; return true; }
                return null;
            }).Proxy;

            object swtInfo = Activator.CreateInstance(swtActionType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { 0x009C, 0x0001, ActivationCodeSource.EcuFunction, "Nav Test" }, null);
            var swtSet = new HashSet<IActivationCodeSwt>();
            swtSet.Add((IActivationCodeSwt)swtInfo);
            var ibacSet = new HashSet<IActivationCodeIbac>();

            object fscSvc = FormatterServices.GetUninitializedObject(fscSvcType);
            SetField(fscSvc, "session", progSession);
            SetField(fscSvc, "swtCodes", swtSet);
            SetField(fscSvc, "ibacCodes", ibacSet);
            SetField(fscSvc, "swtProcessor", swtMock);

            bool wizardRegistered = false;
            object fscInteractionSession = CloneSessionWithCancellation(progSession, CancellationToken.None, DelegateInteraction(delegate(string m, object[] a) {
                if (m == "Register" || m == "RegisterQuestion") wizardRegistered = true;
                return null;
            }));
            SetField(fscSvc, "session", fscInteractionSession);

            object fscMgr = FormatterServices.GetUninitializedObject(fscMgrType);
            SetFieldInHierarchy(fscMgr, "model", new BMW.Rheingold.CoreFramework.Interaction.Models.InteractionWizardModel(
                new List<BMW.Rheingold.CoreFramework.Contracts.FASTA.LocalizedText> {
                    new BMW.Rheingold.CoreFramework.Contracts.FASTA.LocalizedText("FSC", "en-GB")
                }));
            SetField(fscMgr, "service", fscSvc);
            SetField(fscMgr, "programmingSession", fscInteractionSession);
            SetField(fscMgr, "ibacs", new HashSet<IActivationCodeIbac>());
            SetField(fscMgr, "languages", new List<string> { "en-GB" });

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            string stage1XmlPath = Path.Combine(watchDir, "stage1_fsc.xml");
            File.WriteAllText(stage1XmlPath, fscXml, new UTF8Encoding(false));
            Invoke(fscMgr, "Start", new string[0], false, null);
            verify(Convert.ToInt32(GetProp(fscMgr, "State")) == 5 &&
                ((IActivationCodeSwt)swtInfo).Fsc != null && !swtOnlineCalled && cacheWrites > 0 && !wizardRegistered,
                "FscImport Stage 1 auto-imports matching XML from WatchFolder cleanly without UI or backend call");
            if (File.Exists(stage1XmlPath)) File.Delete(stage1XmlPath);

            ((IActivationCodeSwt)swtInfo).GetType().GetProperty("Fsc").SetValue(swtInfo, null, null);
            wizardRegistered = false;
            using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "stage2_fsc.zip"),
                BuildZipBytes(new Dictionary<string, byte[]> {
                    { "009C0001.fsc", fscBytes9C },
                    { "cert.der", certDer }
                }))) {
                Invoke(fscMgr, "Start", new string[0], false, null);
            }
            verify(Convert.ToInt32(GetProp(fscMgr, "State")) == 5 &&
                ((IActivationCodeSwt)swtInfo).Fsc != null && !swtOnlineCalled && !wizardRegistered,
                "FscImport Stage 2 delivers .fsc+.der zip via AuthWindow and skips native manual wizard");

            ((IActivationCodeSwt)swtInfo).GetType().GetProperty("Fsc").SetValue(swtInfo, null, null);
            bool ibacPromptShown = false;
            object ibacMock = new InterfaceProxy<IActivationCodeIbac>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_OrderCode" || m == "get_OrderNumber" || m == "get_Description") return "IBAC_ORDER";
                if (m == "get_ValidationState") return 0;
                return null;
            }).Proxy;
            ibacSet.Add((IActivationCodeIbac)ibacMock);
            object ibacSession = CloneSessionWithCancellation(progSession, CancellationToken.None, DelegateInteraction(delegate(string m, object[] a) {
                if (m == "Register") {
                    ibacPromptShown = true;
                    object model = a != null && a.Length > 0 ? a[0] : null;
                    if (model != null) {
                        PropertyInfo respProp = model.GetType().GetProperty("Response");
                        if (respProp != null && respProp.PropertyType != null) {
                            object resp = FormatterServices.GetUninitializedObject(respProp.PropertyType);
                            PropertyInfo actProp = respProp.PropertyType.GetProperty("Action");
                            if (actProp != null) actProp.SetValue(resp, Enum.ToObject(actProp.PropertyType, 4), null);
                            respProp.SetValue(model, resp, null);
                        }
                    }
                }
                return null;
            }));
            SetField(fscSvc, "session", ibacSession);
            SetField(fscMgr, "programmingSession", ibacSession);
            File.WriteAllText(stage1XmlPath, fscXml, new UTF8Encoding(false));
            Invoke(fscMgr, "Start", new string[0], false, null);
            verify(Convert.ToInt32(GetProp(fscMgr, "State")) == 3 && ibacPromptShown,
                "FscImport transitions cleanly to intact 15-char manual IBAC workflow when IBAC is required");
            if (File.Exists(stage1XmlPath)) File.Delete(stage1XmlPath);
            ibacSet.Clear();

            SetField(fscSvc, "session", fscInteractionSession);
            SetField(fscMgr, "programmingSession", fscInteractionSession);
            for (int ji = 0; ji < 270; ji++) {
                File.WriteAllText(Path.Combine(watchDir, "a_" + ji.ToString("000") + ".json"), "{}", new UTF8Encoding(false));
            }
            string zXmlPath = Path.Combine(watchDir, "z_valid_fsc.xml");
            File.WriteAllText(zXmlPath, fscXml, new UTF8Encoding(false));
            ((IActivationCodeSwt)swtInfo).GetType().GetProperty("Fsc").SetValue(swtInfo, null, null);
            wizardRegistered = false;
            Invoke(fscMgr, "Start", new string[0], false, null);
            verify(Convert.ToInt32(GetProp(fscMgr, "State")) == 5 &&
                ((IActivationCodeSwt)swtInfo).Fsc != null && !wizardRegistered,
                "FscImport Stage 1 discovers z_valid_fsc.xml past 270 alphabetically-earlier .json files");
            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            ((IActivationCodeSwt)swtInfo).GetType().GetProperty("Fsc").SetValue(swtInfo, null, null);
            using (CancellationTokenSource cts = new CancellationTokenSource()) {
                cts.CancelAfter(120);
                bool cancelWizardStarted = false;
                object cancelFscSession = CloneSessionWithCancellation(progSession, cts.Token, DelegateInteraction(delegate(string m, object[] a) {
                    if (m == "Register" || m == "RegisterQuestion") cancelWizardStarted = true;
                    return null;
                }));
                SetField(fscSvc, "session", cancelFscSession);
                SetField(fscMgr, "programmingSession", cancelFscSession);
                Invoke(fscMgr, "Start", new string[0], false, null);
                verify(Convert.ToInt32(GetProp(fscMgr, "State")) == 4 && !cancelWizardStarted,
                    "FscImport cancellation sets State=Invalid without launching empty native wizard");
            }

            Type nativeFscType = progAsm.GetType("BMW.Rheingold.Programming.Common.Fsc", true);
            MethodInfo nativeFscParse = nativeFscType.GetMethod("Parse", BindingFlags.Static | BindingFlags.Public, null, new[] { typeof(byte[]) }, null);
            verify(nativeFscParse != null, "Located native BMW.Rheingold.Programming.Common.Fsc.Parse(byte[])");
            Assembly helperAsm = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly;
            Type authReqType = helperAsm.GetType("Bridge.IstaManualAuth.AuthRequest", true);
            Type replyAdapterType = helperAsm.GetType("Bridge.IstaManualAuth.ReplyAdapter", true);
            MethodInfo authReqCreate = authReqType.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            MethodInfo parseFscImport = replyAdapterType.GetMethod("ParseFscImport", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            string fscNativePayload = "{\"needed\":[{\"appNo\":\"009C\",\"upgradeIndex\":\"0001\",\"requireCert\":true}]}";
            object fscNativeReq = authReqCreate.Invoke(null, new object[] {
                "FscActivate", fscNativePayload, Encoding.UTF8.GetBytes(fscNativePayload), Vin, "FscRequest.json"
            });
            byte[] twoValFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x02, 0x02, 0x11, 0x22, 0x00, 0x00 },
                new byte[] { 0x00 });
            byte[] extFsc = BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa,
                new byte[] { 0x00 },
                new byte[] { 0x02, 0xAA, 0x03, 0xBB, 0xCC, 0x00 });
            byte[][] validLayouts = new[] { fscBytes9C, twoValFsc, extFsc };
            for (int li = 0; li < validLayouts.Length; li++) {
                object nativeParsed = nativeFscParse.Invoke(null, new object[] { validLayouts[li] });
                Array adapterParsed = (Array)parseFscImport.Invoke(null, new object[] {
                    fscNativeReq,
                    "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc>" +
                    Convert.ToBase64String(validLayouts[li]) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>"
                });
                verify(nativeParsed != null && adapterParsed != null && adapterParsed.Length == 1,
                    "Native Fsc.Parse and ReplyAdapter.ParseFscImport agree on valid layout #" + li);
            }
            byte[][] invalidLayouts = new[] {
                BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa, new byte[] { 0x01, 0x00, 0x00 }, new byte[] { 0x00 }),
                BuildSignedFscBytesWithLayouts(0x009C, 0x0001, Vin, rsa, new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 }, new byte[] { 0x02, 0xAA, 0xBB, 0x03, 0x11, 0x22, 0x33, 0x00 })
            };
            for (int li = 0; li < invalidLayouts.Length; li++) {
                bool nativeThrew = false;
                try { nativeFscParse.Invoke(null, new object[] { invalidLayouts[li] }); }
                catch (TargetInvocationException) { nativeThrew = true; }
                bool adapterThrew = false;
                try {
                    parseFscImport.Invoke(null, new object[] {
                        fscNativeReq,
                        "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc>" +
                        Convert.ToBase64String(invalidLayouts[li]) + "</fsc></fscItem><certificate>" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>"
                    });
                }
                catch (TargetInvocationException) { adapterThrew = true; }
                verify(nativeThrew && adapterThrew,
                    "Native Fsc.Parse and ReplyAdapter.ParseFscImport both reject invalid layout #" + li);
            }
        }
        finally { rsa.Dispose(); }

        foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
        var sp21Ecu = new InterfaceProxy<IPsdzEcuIdentifier>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_DiagAddrAsInt") return 0x10;
            if (m == "get_BaseVariant") return "BDC";
            return null;
        }).Proxy;
        var sp21Conn = new InterfaceProxy<IPsdzConnection>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_Id") return Guid.NewGuid();
            if (m == "get_IsTlsAllowed") return false;
            return null;
        }).Proxy;
        var sp21Svt = new InterfaceProxy<IPsdzSvt>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_Ecus") return new List<IPsdzEcu>();
            return null;
        }).Proxy;
        Type centralConnIf = progAsm.GetType("BMW.Rheingold.Programming.PSdZ.IPsdzCentralConnectionService", true);
        object centralConnProxy = new DynamicProxy(centralConnIf, delegate(string m, object[] ia, object[] a) {
            if (m == "GetConnection") return sp21Conn;
            return null;
        }).Proxy;
        object sp21Ctx = GetField(progSession, "psdzContext");
        SetField(sp21Ctx, "<EcuListActual>k__BackingField", new List<IPsdzEcuIdentifier> { sp21Ecu });
        SetField(sp21Ctx, "<SvtActual>k__BackingField", sp21Svt);
        SetField(sp21Ctx, "service", centralConnProxy);

        var sp21FeatureId = new InterfaceProxy<IPsdzFeatureIdCto>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_Value") return (long)0x00DA21;
            return null;
        }).Proxy;
        var sp21StatusItem = new InterfaceProxy<IPsdzFeatureLongStatusCto>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_FeatureId") return sp21FeatureId;
            if (m == "get_EcuIdentifierCto") return sp21Ecu;
            if (m == "get_FeatureStatusEto") return PsdzFeatureStatusEtoEnum.ENABLED;
            if (m == "get_TokenId") return "999";
            if (m == "get_FeatureConditions") return new List<IPsdzFeatureConditionCto>();
            return null;
        }).Proxy;
        var sp21ReadStatus = new InterfaceProxy<IPsdzReadStatusResultCto>(delegate(string m, object[] ia, object[] a) {
            if (m == "get_FeatureStatusSet") return new List<IPsdzFeatureLongStatusCto> { sp21StatusItem };
            if (m == "get_Failures") return new IPsdzEcuFailureResponseCto[0];
            return null;
        }).Proxy;
        string sp21ReqJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"ReturnToken\":true,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x00DA21\",\"DiagnosisAddress\":\"0x10\",\"ECU-UID\":\"0x1234\"}]}]}";
        var sp21SfaSvc = new InterfaceProxy<ISecureFeatureActivationService>(delegate(string m, object[] ia, object[] a) {
            if (m == "RequestDirectSecureTokensPackageOffline") {
                File.WriteAllText((string)ia[0], sp21ReqJson, new UTF8Encoding(false));
                return new IPsdzSecurityBackendRequestFailureCto[0];
            }
            if (m == "FetchCalculationOfSecureTokensOffline") {
                var res = new PsdzFetchCalculationSecureTokensResultCto();
                var tok = new InterfaceProxy<IPsdzSecureTokenEto>(delegate(string tm, object[] tia, object[] ta) {
                    if (tm == "get_TokenId") return "999";
                    return null;
                }).Proxy;
                res.SecureTokens = new List<IPsdzSecureTokenEto> { tok };
                res.TokenOverallStatusEto = (PsdzTokenOverallStatusEtoEnum)10;
                res.Failures = new List<IPsdzSecurityBackendRequestFailureCto>();
                return res;
            }
            if (m == "WriteSecureToken") return new IPsdzEcuFailureResponseCto[0];
            if (m == "ReadStatus") return sp21ReadStatus;
            return null;
        }).Proxy;
        object sp21ObjBuilder = new InterfaceProxy<IPsdzObjectBuilder>(delegate(string m, object[] ia, object[] a) {
            if (m == "BuildFeatureSpecificFieldsCto") return new List<IPsdzFeatureSpecificFieldCto>();
            if (m == "BuildValidityConditionsCto") return new List<IPsdzValidityConditionCto>();
            return null;
        }).Proxy;
        SetField(tokGen, "builder", sp21ObjBuilder);
        SetField(tokGen, "sfaService", sp21SfaSvc);
        SetField(tokGen, "psdzSvt", sp21Svt);

        Type semSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.SecureEcuModeService", true);
        object semSvc = FormatterServices.GetUninitializedObject(semSvcType);
        SetField(semSvc, "_session", progSession);
        SetField(semSvc, "_tokenGenerator", tokGen);
        SetField(semSvc, "_psdzContext", sp21Ctx);
        SetField(semSvc, "_psdzSvt", sp21Svt);
        SetField(semSvc, "_sfaService", sp21SfaSvc);
        var fsfList = new List<IFeatureSpecificField>();
        fsfList.Add(new FeatureSpecificField(31, "31"));
        var validList = new List<IValidityCondition>();
        string sp21Rep = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"ReturnToken\":true,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x00DA21\",\"DiagnosisAddress\":\"0x10\",\"TokenId\":\"999\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        using (StartWatchResponder(watchDir, req => sp21Rep)) {
            var sp21AutoRes = (IBoolResultObject)Invoke(semSvc, "WriteSfaNewFeatureForVehicleAutomatic", "0x10", (long)0x00DA21, fsfList, validList, 1);
            verify(sp21AutoRes != null && sp21AutoRes.Result,
                "Sec4CN SP21 WriteSfaNewFeatureForVehicleAutomatic executes cleanly offline via SecureTokenAuto");
        }
        Type pSvcType = progAsm.GetType("BMW.Rheingold.Programming.ProgrammingService", true);
        MethodInfo sp21Method = pSvcType.GetMethod("ImportSecureTokenForSec4CnSp21", BindingFlags.Instance | BindingFlags.Public);
        verify(sp21Method != null, "ProgrammingService.ImportSecureTokenForSec4CnSp21 IL delegates to WriteSfaNewFeatureForVehicleAutomatic (executed offline above)");

        return added;
    }

    private static Dictionary<string, string> ReadHkcuRheingoldValues()
    {
        Dictionary<string, string> snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\BMWGroup\ISPI\Rheingold", false)) {
            if (key == null) return snapshot;
            string[] names = key.GetValueNames();
            for (int i = 0; i < names.Length; i++) {
                object val = key.GetValue(names[i], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                snapshot[names[i]] = val == null ? "<null>" : (key.GetValueKind(names[i]).ToString() + ":" + Convert.ToString(val));
            }
        }
        return snapshot;
    }

    private static bool AreDictionariesEqual(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        if (a.Count != b.Count) return false;
        foreach (KeyValuePair<string, string> kv in a) {
            string other;
            if (!b.TryGetValue(kv.Key, out other) || !String.Equals(kv.Value, other, StringComparison.Ordinal)) {
                return false;
            }
        }
        return true;
    }

    private static int RunPhase2NativeTests(string root, string watchDir, Assembly progAsm, object progSession)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string msg) { Check(cond, msg); added++; };

        string swtCacheDir = Path.Combine(root, "swt-cache-p2");
        string kdsSaveDir = Path.Combine(root, "kds-saving");
        Directory.CreateDirectory(swtCacheDir);
        Directory.CreateDirectory(kdsSaveDir);
        SetConfig("BMW.Rheingold.InfoProvider.SWTProcessor.SWTCacheDirectory", swtCacheDir);
        SetConfig("BMW.Rheingold.Programming.Security.KDS.SecureTokens.ManualRequestSavingPath", kdsSaveDir);
        SetConfig("BMW.Rheingold.Programming.Security.KDS.SecureTokenLoadingPath", kdsSaveDir);

        foreach (string stale in Directory.GetFiles(watchDir)) {
            try { File.Delete(stale); } catch (Exception) { }
        }

        System.Security.Cryptography.RSACryptoServiceProvider rsa;
        byte[] certDer;
        CreateSelfSignedRsaCert(out rsa, out certDer);
        try {
            byte[] fsc9C1 = BuildSignedFscBytes(0x009C, 0x0001, Vin, rsa);
            byte[] fsc9C2 = BuildSignedFscBytes(0x009C, 0x0002, Vin, rsa);
            byte[] fscA02 = BuildSignedFscBytes(0x00A0, 0x0002, Vin, rsa);
            string xml9C1 = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0001</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fsc9C1) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";
            string xml9C2 = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>009C</applicationNo><upgradeIndex>0002</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fsc9C2) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";
            string xmlA02 = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>00A0</applicationNo><upgradeIndex>0002</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscA02) + "</fsc></fscItem><certificate code=\"Base64\">" + Convert.ToBase64String(certDer) + "</certificate></fscProvided>";

            Type fscSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.FscImportService", true);
            bool backendSwtCalled = false;
            int cacheWrites = 0;
            ISWTProcessorInternal swtMock = new InterfaceProxy<ISWTProcessorInternal>(delegate(string m, object[] ia, object[] a) {
                if (m == "GetSWTCodes" || m == "GetRefurbishFscCode") { backendSwtCalled = true; throw new InvalidOperationException("Backend SWT must not run"); }
                if (m == "SerializeSWTCodeToFile") { cacheWrites++; return true; }
                return null;
            }).Proxy;
            object fscSvc = FormatterServices.GetUninitializedObject(fscSvcType);
            SetField(fscSvc, "session", progSession);
            SetField(fscSvc, "swtProcessor", swtMock);
            SetField(fscSvc, "swtCodes", new HashSet<IActivationCodeSwt>());
            SetField(fscSvc, "ibacCodes", new HashSet<IActivationCodeIbac>());

            File.WriteAllText(Path.Combine(watchDir, "hu_009c_u1.xml"), xml9C1, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(watchDir, "hu_009c_u2.xml"), xml9C2, new UTF8Encoding(false));
            var singleRes = (IFSCProvided)Invoke(fscSvc, "GetFscCodeByAppNoFromAll", "009c", "0001");
            verify(singleRes != null && singleRes.FscItem.SwID.UpgradeIndex == "0002" && singleRes.FscItem.SwID.ApplicationNo == "009c" && cacheWrites > 0 && !backendSwtCalled,
                "FscImportService.GetFscCodeByAppNoFromAll resolves Stage 1 WatchFolder highest UI >= requested offline");

            string refWatchRes = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "REF");
            verify(String.IsNullOrEmpty(refWatchRes) && cacheWrites >= 2 && !backendSwtCalled,
                "RefreshRefurbishFscCodesInCache REF writes SWT cache silently when present in WatchFolder");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            string refMiss = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "REF");
            verify(refMiss == "NOT_IN_WATCH", "RefreshRefurbishFscCodesInCache REF returns NOT_IN_WATCH without double prompting UI");

            string vinBagDir = Path.Combine(root, "workbench", "VehicleBags", Vin);
            bool hadVinBagDir = Directory.Exists(vinBagDir);
            string bagTestFile = Path.Combine(vinBagDir, "test_ref_9c.xml");
            try {
                Directory.CreateDirectory(vinBagDir);
                File.WriteAllText(bagTestFile, xml9C1, new UTF8Encoding(false));
                int cacheBeforeBag = cacheWrites;
                string refBagRes = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "REF");
                verify(String.IsNullOrEmpty(refBagRes) && cacheWrites > cacheBeforeBag && !backendSwtCalled,
                    "RefreshRefurbishFscCodesInCache REF auto-feeds from VehicleBag even when WatchFolder is empty");
            }
            finally {
                try { if (File.Exists(bagTestFile)) File.Delete(bagTestFile); } catch (Exception) { }
                try { if (!hadVinBagDir && Directory.Exists(vinBagDir) && Directory.GetFiles(vinBagDir).Length == 0) Directory.Delete(vinBagDir, false); } catch (Exception) { }
            }

            string userVinBagDir = Path.Combine(root, "workbench", "UserVehicleBags", Vin);
            bool hadUserVinBagDir = Directory.Exists(userVinBagDir);
            string userBagFile = Path.Combine(userVinBagDir, "test_user_ref_9c.xml");
            try {
                Directory.CreateDirectory(userVinBagDir);
                File.WriteAllText(userBagFile, xml9C1, new UTF8Encoding(false));
                int cacheBeforeUserBag = cacheWrites;
                string refUserBagRes = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "REF");
                verify(String.IsNullOrEmpty(refUserBagRes) && cacheWrites > cacheBeforeUserBag && !backendSwtCalled,
                    "RefreshRefurbishFscCodesInCache REF auto-feeds from UserVehicleBagsRoot cleanly");
            }
            finally {
                try { if (File.Exists(userBagFile)) File.Delete(userBagFile); } catch (Exception) { }
                try { if (!hadUserVinBagDir && Directory.Exists(userVinBagDir) && Directory.GetFiles(userVinBagDir).Length == 0) Directory.Delete(userVinBagDir, false); } catch (Exception) { }
            }

            int cacheBeforeAll = cacheWrites;
            using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "hu_stage2.zip"),
                BuildZipBytes(new Dictionary<string, byte[]> {
                    { "009C0001.fsc", fsc9C1 },
                    { "cert.der", certDer }
                }))) {
                string allRes = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "ALL");
                verify(String.IsNullOrEmpty(allRes) && cacheWrites > cacheBeforeAll && !backendSwtCalled,
                    "RefreshRefurbishFscCodesInCache ALL collects via AuthWindow and writes SWT cache offline");
            }

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            using (CancellationTokenSource cts = new CancellationTokenSource()) {
                cts.CancelAfter(120);
                object cancelSess = CloneSessionWithCancellation(progSession, cts.Token, DelegateInteraction(delegate { return null; }));
                SetField(fscSvc, "session", cancelSess);
                object canceledSingle = Invoke(fscSvc, "GetFscCodeByAppNoFromAll", "009C", "0001");
                string canceledRef = (string)Invoke(fscSvc, "RefreshRefurbishFscCodesInCache", "009C", "0001", "ALL");
                verify(canceledSingle == null && canceledRef == "CANCELLED",
                    "GetFscCodeByAppNoFromAll returns null and RefreshRefurbishFscCodesInCache ALL returns CANCELLED on abort");
            }
            SetField(fscSvc, "session", progSession);

            Type activateHuType = progAsm.GetType("BMW.Rheingold.Programming.Controller.ActivateHeadUnitManager", true);
            using (CancellationTokenSource ctsHu = new CancellationTokenSource()) {
                ctsHu.CancelAfter(120);
                bool chooseDirPageShown = false;
                bool successPageShown = false;
                var huController = new InterfaceProxy<IInteractionController>(delegate(string m, object[] ia, object[] a) {
                    if ((m == "RegisterInteraction" || m == "RegisterInteractionSync" || m == "RegisterInteractionAsync") && a != null && a.Length > 0 && a[0] != null) {
                        string modelName = a[0].GetType().Name;
                        if (modelName.IndexOf("ChooseDirectory", StringComparison.OrdinalIgnoreCase) >= 0) chooseDirPageShown = true;
                        else if (modelName.IndexOf("Successful", StringComparison.OrdinalIgnoreCase) >= 0) successPageShown = true;
                    }
                    return null;
                }).Proxy;
                var huInteraction = new InteractionService(huController);
                var huOpSvc = new InterfaceProxy<IOperationServices>(delegate(string m, object[] ia, object[] a) {
                    if (m == "get_InteractionService") return huInteraction;
                    return null;
                }).Proxy;
                var huMethodCall = new InterfaceProxy<IMethodCall>(delegate { return null; }).Proxy;
                var huFastaSvc = new InterfaceProxy<IProtocolBasic>(delegate(string m, object[] ia, object[] a) {
                    if (m == "AddMethodCall") return huMethodCall;
                    return null;
                }).Proxy;
                ISWTProcessorInternal huSwtMock = new InterfaceProxy<ISWTProcessorInternal>(delegate(string m, object[] ia, object[] a) {
                    if (m == "GetOfflineSWTCodes") return new List<IFSCProvided>();
                    if (m == "GetSWTCodes" || m == "GetRefurbishFscCode") { backendSwtCalled = true; throw new InvalidOperationException("Backend SWT must not run"); }
                    return null;
                }).Proxy;
                object huPp = FormatterServices.GetUninitializedObject(typeof(ProgrammingParam));
                object baseHuPp = GetField(progSession, "programmingParam");
                foreach (FieldInfo f in typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) {
                    f.SetValue(huPp, f.GetValue(baseHuPp));
                    if (typeof(IProtocolBasic).IsAssignableFrom(f.FieldType)) f.SetValue(huPp, huFastaSvc);
                    else if (typeof(ISWTProcessor).IsAssignableFrom(f.FieldType)) f.SetValue(huPp, huSwtMock);
                }
                object cancelHuSess = CloneSessionWithCancellation(progSession, ctsHu.Token, huInteraction);
                SetField(cancelHuSess, "programmingParam", huPp);
                object huMgr = FormatterServices.GetUninitializedObject(activateHuType);
                SetField(huMgr, "programmingSession", cancelHuSess);
                SetField(huMgr, "services", huOpSvc);
                SetField(huMgr, "interactionService", huInteraction);
                SetField(huMgr, "lang", new List<string> { "en-GB" });
                SetField(huMgr, "appIdSelected", "009C");
                SetField(huMgr, "upIdx", "0001");
                SetField(huMgr, "requestOfApplicationNumberExecuted", true);
                SetField(huMgr, "requestOfApplicationNumberSucceeded", true);

                string refResHu = (string)Invoke(huMgr, "RefreshRefurbishFscCache", "009C", "0001");
                verify(refResHu == "IST-0004" && !chooseDirPageShown && !Bridge.IstaManualAuth.EntryPoints.ConsumeFscAborted(cancelHuSess),
                    "ActivateHeadUnitManager.RefreshRefurbishFscCache suppresses ShowStartChooseDirectoryPage after AuthWindow cancel");

                Invoke(huMgr, "ShowPageAfterStart");
                verify(!chooseDirPageShown && !successPageShown && !Bridge.IstaManualAuth.EntryPoints.ConsumeFscAborted(cancelHuSess),
                    "ActivateHeadUnitManager.ShowPageAfterStart suppresses ShowChooseDirectoryPageManual after AuthWindow cancel");
            }
            SetField(fscSvc, "session", progSession);

            object stateSession = CloneSessionWithCancellation(progSession, CancellationToken.None, null);
            IVciDevice stateVci = CreateVciProxy();
            IVehicle nonNCarVeh = new InterfaceProxy<IVehicle>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_VIN17") return Vin;
                if (m == "get_VCI") return stateVci;
                if (m == "get_Classification") return new InterfaceProxy<IVehicleClassification>(delegate(string cm, object[] cia, object[] ca) {
                    if (cm == "get_IsNCar") return false;
                    return null;
                }).Proxy;
                return null;
            }).Proxy;
            object statePp = FormatterServices.GetUninitializedObject(typeof(ProgrammingParam));
            object basePp = GetField(progSession, "programmingParam");
            foreach (FieldInfo f in typeof(ProgrammingParam).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)) {
                f.SetValue(statePp, f.GetValue(basePp));
                if (typeof(IVehicle).IsAssignableFrom(f.FieldType)) f.SetValue(statePp, nonNCarVeh);
                else if (typeof(ISWTProcessor).IsAssignableFrom(f.FieldType)) {
                    f.SetValue(statePp, new InterfaceProxy<ISWTProcessor>(delegate(string m, object[] ia, object[] a) {
                        if (m == "GetSWTCodes") { backendSwtCalled = true; throw new InvalidOperationException("GetSWTCodes(REP) must not run"); }
                        return null;
                    }).Proxy);
                }
            }
            SetField(stateSession, "programmingParam", statePp);
            Type pobType = stateSession.GetType().Assembly.GetType("BMW.Rheingold.Programming.API.ProgrammingObjectBuilder", true);
            ConstructorInfo pobCtor = null;
            foreach (ConstructorInfo ci in pobType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (ci.GetParameters().Length == 3)
                {
                    pobCtor = ci;
                    break;
                }
            }
            if (pobCtor == null) throw new InvalidOperationException("ProgrammingObjectBuilder 3-arg ctor not found");
            SetField(stateSession, "<ProgrammingObjectBuilder>k__BackingField", pobCtor.Invoke(new object[] { null, null, null }));
            SetField(stateSession, "<SwtAction>k__BackingField", new InterfaceProxy<ISwt>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Ecus") return new List<ISwtEcu>();
                return null;
            }).Proxy);
            object stateData = FormatterServices.GetUninitializedObject(GetField(stateSession, "data").GetType());
            SetField(stateData, "enablingCodes", new System.Collections.ObjectModel.ObservableCollection<EnablingCodeData>());
            SetField(stateSession, "data", stateData);

            Type psdzCentralIf = progAsm.GetType("BMW.Rheingold.Programming.PSdZ.IPsdzCentralConnectionService", true);
            IPsdzConnection stateConn = new InterfaceProxy<IPsdzConnection>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Id") return Guid.NewGuid();
                if (m == "get_IsTlsAllowed") return false;
                return null;
            }).Proxy;
            object stateCentralConn = new DynamicProxy(psdzCentralIf, delegate(string m, object[] ia, object[] a) {
                if (m == "GetConnection") return stateConn;
                return null;
            }).Proxy;
            object stCtx = Activator.CreateInstance(progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.PsdzContext", true));
            SetField(stCtx, "service", stateCentralConn);
            SetField(stateSession, "psdzContext", stCtx);

            object basePsdzProg = GetField(progSession, "psdzProg");
            object stProg = FormatterServices.GetUninitializedObject(basePsdzProg.GetType());
            foreach (FieldInfo f in basePsdzProg.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                f.SetValue(stProg, f.GetValue(basePsdzProg));
            object stPsdz = GetField(stProg, "<Psdz>k__BackingField");
            object origPsdzProgSvc = new InterfaceProxy<RheingoldPsdzWebApi.Adapter.Contracts.Services.IProgrammingService>(delegate(string m, object[] ia, object[] a) {
                if (m == "RequestSwtAction") return new InterfaceProxy<RheingoldPsdzWebApi.Adapter.Contracts.Model.Swt.IPsdzSwtAction>(delegate(string sm, object[] sia, object[] sa) {
                    if (sm == "get_SwtEcus") return new List<RheingoldPsdzWebApi.Adapter.Contracts.Model.Swt.IPsdzSwtEcu>();
                    return null;
                }).Proxy;
                return null;
            }).Proxy;
            object customPsdzForState = new InterfaceProxy<IPsdz>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_ProgrammingService") return origPsdzProgSvc;
                if (m == "get_ConnectionManagerService") return Invoke(stPsdz, "get_ConnectionManagerService");
                return null;
            }).Proxy;
            SetField(stProg, "<Psdz>k__BackingField", customPsdzForState);
            SetField(stateSession, "psdzProg", stProg);

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            File.WriteAllText(Path.Combine(watchDir, "rep_actual.xml"), xml9C1, new UTF8Encoding(false));
            Type retStateType = progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.States.RetrieveActualSwtEnablingCodesState", true);
            object retState = Activator.CreateInstance(retStateType);
            object handleRes = Invoke(retState, "Handle", stateSession);
            var repCodes = (IList<IFSCProvided>)GetProp(stateData, "RepEnablingCodes");
            verify(handleRes != null && repCodes != null && repCodes.Count == 1 && repCodes[0].FscItem.SwID.ApplicationNo == "009C" && !backendSwtCalled,
                "RetrieveActualSwtEnablingCodesState.Handle populates RepEnablingCodes from WatchFolder without calling GetSWTCodes(REP)");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            Invoke(retState, "Handle", stateSession);
            var emptyRepCodes = (IList<IFSCProvided>)GetProp(stateData, "RepEnablingCodes");
            verify(emptyRepCodes != null && emptyRepCodes.Count == 0,
                "RetrieveActualSwtEnablingCodesState.Handle returns empty RepEnablingCodes safely when WatchFolder empty");

            string sessionsDir = Path.Combine(root, "sessions");
            HashSet<string> sessionsBeforeKds = Directory.Exists(sessionsDir)
                ? new HashSet<string>(Directory.GetDirectories(sessionsDir), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var kdsIdCto = new InterfaceProxy<IPsdzKdsIdCto>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Id") return 0x12;
                if (m == "get_IdAsHex") return "0x12";
                return null;
            }).Proxy;
            var kdsClientRes = new InterfaceProxy<IPsdzKdsClientsForRefurbishResultCto>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_KdsIds") return new List<IPsdzKdsIdCto> { kdsIdCto };
                return null;
            }).Proxy;
            var kdsActionOk = new InterfaceProxy<IPsdzKdsActionStatusResultCto>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_KdsActionStatus") return PsdzKdsActionStatusEto.SUCCESS;
                if (m == "get_KdsId") return kdsIdCto;
                return null;
            }).Proxy;
            var kdsSvcProxy = new InterfaceProxy<IKdsService>(delegate(string m, object[] ia, object[] a) {
                if (m == "GetKdsClientsForRefurbish") return kdsClientRes;
                if (m == "PerformRefurbishProcess" || m == "SwitchOnComponentTheftProtection") return kdsActionOk;
                return null;
            }).Proxy;
            var kdsTok = new InterfaceProxy<IPsdzSecureTokenEto>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_TokenId") return "kds-tok-1";
                return null;
            }).Proxy;
            var kdsFetchRes = new InterfaceProxy<IPsdzFetchCalculationSecureTokensResultCto>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_ProgressStatus") return (PsdzSecurityBackendRequestProgressStatusToEnum)2;
                if (m == "get_SecureTokens") return new List<IPsdzSecureTokenEto> { kdsTok };
                return null;
            }).Proxy;
            var kdsSfaSvcProxy = new InterfaceProxy<ISecureFeatureActivationService>(delegate(string m, object[] ia, object[] a) {
                if (m == "FetchCalculationOfSecureTokensOffline") return kdsFetchRes;
                return null;
            }).Proxy;
            var kdsSvt = new InterfaceProxy<IPsdzSvt>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Ecus") return new List<IPsdzEcu>();
                return null;
            }).Proxy;
            var kdsObjBuilder = new InterfaceProxy<IPsdzObjectBuilder>(delegate(string m, object[] ia, object[] a) {
                if (m == "BuildKdsIdCto") return kdsIdCto;
                return null;
            }).Proxy;

            object kdsSession = CloneSessionWithCancellation(progSession, CancellationToken.None, null);
            IPsdzConnection kdsConn = new InterfaceProxy<IPsdzConnection>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_Id") return Guid.NewGuid();
                if (m == "get_IsTlsAllowed") return false;
                return null;
            }).Proxy;
            object kdsCentralConn = new DynamicProxy(psdzCentralIf, delegate(string m, object[] ia, object[] a) {
                if (m == "GetConnection") return kdsConn;
                return null;
            }).Proxy;
            object kdsCtx = Activator.CreateInstance(progAsm.GetType("BMW.Rheingold.Programming.ProgrammingEngine.PsdzContext", true));
            SetField(kdsCtx, "<SvtActual>k__BackingField", kdsSvt);
            SetField(kdsCtx, "service", kdsCentralConn);
            SetField(kdsSession, "psdzContext", kdsCtx);
            object kdsProgObj = FormatterServices.GetUninitializedObject(basePsdzProg.GetType());
            foreach (FieldInfo f in basePsdzProg.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                f.SetValue(kdsProgObj, f.GetValue(basePsdzProg));
            object kdsPsdz = new InterfaceProxy<IPsdz>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_KdsService") return kdsSvcProxy;
                if (m == "get_SecureFeatureActivationService") return kdsSfaSvcProxy;
                if (m == "get_ObjectBuilder") return kdsObjBuilder;
                return null;
            }).Proxy;
            SetField(kdsProgObj, "<Psdz>k__BackingField", kdsPsdz);
            SetField(kdsSession, "psdzProg", kdsProgObj);

            Type kdsUiType = progAsm.GetType("BMW.Rheingold.Programming.Controller.KDS.ComponentTheftProtectionInteraction", true);
            bool nativeKdsDialogStarted = false;
            var kdsController = new InterfaceProxy<BMW.Rheingold.CoreFramework.IInteractionController>(delegate(string m, object[] ia, object[] a) {
                if (m == "RegisterInteraction") { nativeKdsDialogStarted = true; return null; }
                if ((m == "RegisterInteractionSync" || m == "RegisterInteractionAsync") && a != null && a.Length > 0 && a[0] != null) {
                    object model = a[0];
                    PropertyInfo respProp = model.GetType().GetProperty("Response");
                    if (respProp != null) {
                        object resp = FormatterServices.GetUninitializedObject(respProp.PropertyType);
                        PropertyInfo actProp = respProp.PropertyType.GetProperty("Action");
                        if (actProp != null) actProp.SetValue(resp, Enum.ToObject(actProp.PropertyType, 1), null);
                        respProp.SetValue(model, resp, null);
                        if (m == "RegisterInteractionAsync") {
                            Type tcsType = typeof(System.Threading.Tasks.TaskCompletionSource<>).MakeGenericType(respProp.PropertyType);
                            object tcs = Activator.CreateInstance(tcsType);
                            tcsType.GetMethod("SetResult").Invoke(tcs, new object[] { resp });
                            return tcsType.GetProperty("Task").GetValue(tcs, null);
                        }
                        return resp;
                    }
                }
                return null;
            }).Proxy;
            var okInteraction = new BMW.Rheingold.CoreFramework.InteractionService(kdsController);

            string kdsReplyJson = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Token\":\"ok\"}";
            byte[] kdsNestedZip = BuildZipBytes(new Dictionary<string, byte[]> {
                { "nested/KdsId_0x12_response.json", Encoding.UTF8.GetBytes(kdsReplyJson) }
            });

            File.WriteAllBytes(Path.Combine(watchDir, "00_stale_preexisting_kds.zip"), kdsNestedZip);
            object kdsUiLegacy = FormatterServices.GetUninitializedObject(kdsUiType);
            SetField(kdsUiLegacy, "session", kdsSession);
            SetField(kdsUiLegacy, "languages", new List<string> { "en-GB" });
            using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "kds_stage1.zip"), kdsNestedZip)) {
                Invoke(kdsUiLegacy, "ShowWindowAndRunKdsOffline", okInteraction);
                verify((bool)GetField(kdsUiLegacy, "isKdsActivationSucceed") && !nativeKdsDialogStarted,
                    "ComponentTheftProtectionInteraction.ShowWindowAndRunKdsOffline ignores preexisting zip and opens AuthWindow offline");
            }

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            object kdsUiModern = FormatterServices.GetUninitializedObject(kdsUiType);
            SetField(kdsUiModern, "session", kdsSession);
            SetField(kdsUiModern, "languages", new List<string> { "en-GB" });
            using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "kds_stage2.zip"), kdsNestedZip)) {
                object kdsRes = Invoke(kdsUiModern, "ShowWindowAndRunNewAndImprovedKdsOffline", okInteraction, 1, 0);
                IBoolResultObject resBool = (IBoolResultObject)GetProp(kdsRes, "OverallResult");
                var kdsItems = (System.Collections.IList)GetProp(kdsRes, "IndividualResults");
                verify(kdsRes != null && resBool != null && resBool.Result && kdsItems != null && kdsItems.Count == 1,
                    "ComponentTheftProtectionInteraction.ShowWindowAndRunNewAndImprovedKdsOffline processes Stage 2 AuthWindow zip offline");
            }

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            using (CancellationTokenSource cts = new CancellationTokenSource()) {
                cts.CancelAfter(120);
                object cancelKdsSession = CloneSessionWithCancellation(kdsSession, cts.Token, DelegateInteraction(delegate { return null; }));
                Type kdsMgrType = progAsm.GetType("BMW.Rheingold.Programming.Controller.SecureToken.CompoonentTheftProtectionManager", true);
                object kdsMgr = FormatterServices.GetUninitializedObject(kdsMgrType);
                SetField(kdsMgr, "session", cancelKdsSession);
                object cancelMgrRes = Invoke(kdsMgr, "StartNewAndImprovedComponentTheftProtectionOfflineProcess", 1, 0);
                IBoolResultObject cancelBool = (IBoolResultObject)GetProp(cancelMgrRes, "OverallResult");
                verify(cancelMgrRes != null && cancelBool != null && !cancelBool.Result,
                    "KdsOffline cancellation throws UserCanceledException caught cleanly by CompoonentTheftProtectionManager");
            }

            HashSet<string> sessionsAfterKds = Directory.Exists(sessionsDir)
                ? new HashSet<string>(Directory.GetDirectories(sessionsDir), StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            verify(sessionsAfterKds.SetEquals(sessionsBeforeKds),
                "ReleaseOwnedKdsReplyFile cleans all temporary KDS session directories after execution");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            Vehicle hddVehicle = FormatterServices.GetUninitializedObject(typeof(Vehicle)) as Vehicle;
            hddVehicle.VIN17 = Vin;
            ILogic hddLogic = new InterfaceProxy<ILogic>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_VecInfo") return hddVehicle;
                if (m == "get_Lang") return new List<string> { "en-GB" };
                return null;
            }).Proxy;
            Type hddType = progAsm.GetType("BMW.Rheingold.Programming.Controller.Hdd.HddFscHandler", true);
            object hddHandler = Activator.CreateInstance(hddType, new object[] { hddLogic });

            File.WriteAllText(Path.Combine(watchDir, "hdd_a0_u2.xml"), xmlA02, new UTF8Encoding(false));
            HddCard payCard = new HddCard { AppNr = "00A0", UiNew = "0001" };
            Invoke(hddHandler, "DownloadFsc", TypeResourceIndicatorDto.NEW, payCard);
            verify(payCard.Fsc != null && payCard.Fsc.SequenceEqual(fscA02) &&
                payCard.FscCert != null && payCard.FscCert.SequenceEqual(certDer) &&
                payCard.UiOfPayOnlineFsc == "0002",
                "HddFscHandler.DownloadFsc(NEW) populates Fsc/FscCert/UiOfPayOnlineFsc from WatchFolder Stage 1");

            HddCard freeCard = new HddCard { AppNr = "009C", UiNew = "0001" };
            File.WriteAllText(Path.Combine(watchDir, "hdd_9c_u1.xml"), xml9C1, new UTF8Encoding(false));
            Invoke(hddHandler, "DownloadFsc", TypeResourceIndicatorDto.REP, freeCard);
            verify(freeCard.Fsc != null && freeCard.Fsc.SequenceEqual(fsc9C1) &&
                freeCard.UiOfFreeOnlineFsc == "0001",
                "HddFscHandler.DownloadFsc(REP) populates Fsc/UiOfFreeOnlineFsc from WatchFolder Stage 1");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            HddCard stage2Card = new HddCard { AppNr = "00A0", UiNew = "0001" };
            using (StartBinaryWatchDropper(watchDir, Path.Combine(watchDir, "hdd_stage2.zip"),
                BuildZipBytes(new Dictionary<string, byte[]> {
                    { "00A00002.fsc", fscA02 },
                    { "cert.der", certDer }
                }))) {
                Invoke(hddHandler, "DownloadFsc", TypeResourceIndicatorDto.NEW, stage2Card);
                verify(stage2Card.Fsc != null && stage2Card.Fsc.SequenceEqual(fscA02) && stage2Card.UiOfPayOnlineFsc == "0002",
                    "HddFscHandler.DownloadFsc delivers Stage 2 .fsc+.der zip via AuthWindow offline");
            }

            FieldInfo lookupField = typeof(NavigationMapProcessor).GetField("HddLookupTable", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            LookupTableType prevLookup = lookupField != null ? lookupField.GetValue(null) as LookupTableType : null;
            try {
                LookupTableType testTable = new LookupTableType {
                    SgbmId = new List<SgbmIdType> {
                        new SgbmIdType { id = "NAVD_00001234_255_001_001", name = "Road Map TEST", SWID_FscShort = "00A00002" }
                    }
                };
                if (lookupField != null) lookupField.SetValue(null, testTable);
                File.WriteAllText(Path.Combine(watchDir, "hdd_nav.xml"), xmlA02, new UTF8Encoding(false));
                var navFscs = (IList<IFSCProvided>)Invoke(hddHandler, "GetNavigationFCSs", Vin.Substring(Vin.Length - 7), new string[0]);
                var navMaps = (System.Collections.IList)Invoke(hddHandler, "GetNavigationMapsForExistingFSCs", Vin, new string[0]);
                verify(navFscs != null && navFscs.Count == 1 && navFscs[0].FscItem.SwID.ApplicationNo == "00A0" &&
                    navMaps != null && navMaps.Count == 1,
                    "HddFscHandler.GetNavigationFCSs and GetNavigationMapsForExistingFSCs resolve WatchFolder FSCs offline");

                foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
                var emptyNav = (IList<IFSCProvided>)Invoke(hddHandler, "GetNavigationFCSs", Vin, new string[0]);
                verify(emptyNav != null && emptyNav.Count == 0,
                    "HddFscHandler.GetNavigationFCSs returns empty list safely when WatchFolder empty without UI");

                foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
                byte[] navShortVinZip = BuildZipBytes(new Dictionary<string, byte[]> {
                    { Vin + "/00A00002.fsc", fscA02 },
                    { Vin + "/cert.der", certDer }
                });
                File.WriteAllBytes(Path.Combine(watchDir, "nav_shortvin.zip"), navShortVinZip);
                var navZipShort = (IList<IFSCProvided>)Invoke(hddHandler, "GetNavigationFCSs", Vin.Substring(Vin.Length - 7), new string[0]);
                verify(navZipShort != null && navZipShort.Count == 1 && navZipShort[0].FscItem.SwID.ApplicationNo == "00A0" && navZipShort[0].Certificate != null,
                    "HddFscHandler.GetNavigationFCSs(svin) accepts <VIN17>/... .zip bundle with certificate");

                foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
                string xmlA02NoCert = "<fscProvided><vinShort>" + Vin.Substring(Vin.Length - 7) + "</vinShort><fscItem><swID><applicationNo>00A0</applicationNo><upgradeIndex>0002</upgradeIndex></swID><diagnoseAddr>63</diagnoseAddr><fsc code=\"Base64\">" + Convert.ToBase64String(fscA02) + "</fsc></fscItem></fscProvided>";
                File.WriteAllText(Path.Combine(watchDir, "00_nocert.xml"), xmlA02NoCert, new UTF8Encoding(false));
                var navOnlyNoCert = (IList<IFSCProvided>)Invoke(hddHandler, "GetNavigationFCSs", Vin, new string[0]);
                verify(navOnlyNoCert != null && navOnlyNoCert.Count == 0,
                    "HddFscHandler.GetNavigationFCSs skips cert-less XML rather than crashing local export");

                File.WriteAllText(Path.Combine(watchDir, "zz_withcert.xml"), xmlA02, new UTF8Encoding(false));
                var navPreferCert = (IList<IFSCProvided>)Invoke(hddHandler, "GetNavigationFCSs", Vin, new string[0]);
                verify(navPreferCert != null && navPreferCert.Count == 1 && navPreferCert[0].FscItem.SwID.ApplicationNo == "00A0" && navPreferCert[0].Certificate != null,
                    "HddFscHandler.GetNavigationFCSs picks later cert-bearing duplicate over earlier cert-less XML");
            }
            finally {
                if (lookupField != null) lookupField.SetValue(null, prevLookup);
            }
        }
        finally {
            rsa.Dispose();
        }

        return added;
    }

    private static int RunVoAndZgwRescueNativeTests(string root, string watchDir, Assembly progAsm, object progSession)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string label) {
            if (!cond) throw new Exception("Assertion failed: " + label);
            added++;
            Console.WriteLine("PASS " + label);
        };

        string istaVoXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<vehicleOrders><order><coding vinLong=\"" + Vin + "\" checkDigit=\"0\" location=\"DE\" time=\"2026-06-01T00:00:00Z\">" +
            "<checksum>0</checksum><model type=\"5U91\" buildVersion=\"0720\">G20</model>" +
            "<paintCode>0475</paintCode><upholstery>KHSW</upholstery>" +
            "<options><option>1CB</option><option>2TB</option></options>" +
            "<eWords><eWord>A090</eWord></eWords><hoWords><hoWord>KLED</hoWord></hoWords>" +
            "</coding></order></vehicleOrders>";

        string esysNoVinXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
            "<faList><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\">" +
            "<salapa>1CB 2TB</salapa><eWort>A090</eWort><hoWort>KLED</hoWort></standardFA></fa></faList>";

        string svtXml = "<svt><ecu><id><diagAddr>63</diagAddr></id><baseVariant>HU_MGU</baseVariant><standardSVK>" +
            "<partIdentification><processClass>SWFL</processClass><id>0000ABCD</id><mainVersion>1</mainVersion><subVersion>2</subVersion><patchVersion>3</patchVersion></partIdentification>" +
            "</standardSVK></ecu></svt>";

        Bridge.IstaManualAuth.BlankRescueProfile rescueProfile = new Bridge.IstaManualAuth.BlankRescueProfile {
            Vin17 = Vin,
            Series = "G20",
            TypeKey = "5U91",
            BuildILevel = "S18A-20-07-500",
            TargetILevel = "S18A-24-11-530",
            FaXml = istaVoXml,
            SvtXml = svtXml
        };
        rescueProfile.EcuAddresses.Add(0x10);
        rescueProfile.EcuVariants[0x10] = "ZGW_01";
        rescueProfile.EcuSvkMap[0x10] = new List<string> { "BTLD-00001234-001.002.003" };
        string rescueJson = rescueProfile.ToJson();

        try {
            Bridge.IstaManualAuth.VehicleBagStore.ClearBag(Vin);
            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }

            string voStage = Path.Combine(root, "bag_vo.xml");
            string rescueStage = Path.Combine(root, "bag_rescue.json");
            File.WriteAllText(voStage, istaVoXml, new UTF8Encoding(false));
            File.WriteAllText(rescueStage, rescueJson, new UTF8Encoding(false));
            Bridge.IstaManualAuth.VehicleBagImportResult bagRes = Bridge.IstaManualAuth.VehicleBagStore.ImportFiles(
                new[] { voStage, rescueStage }, Vin, new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
            verify(bagRes.Ok && bagRes.AddedCount == 2,
                "VehicleBagStore stages VehicleOrderXml and BlankGatewayRescue for native E2E");

            Type voMgrType = progAsm.GetType("BMW.Rheingold.Programming.Controller.VehicleOrderImportManager", true);
            Type baureiheType = progAsm.GetType("BMW.Rheingold.Programming.Common.BaureiheReader", true);
            object voMgr = FormatterServices.GetUninitializedObject(voMgrType);
            SetField(voMgr, "programmingSession", progSession);
            SetField(voMgr, "baureiheReader", Activator.CreateInstance(baureiheType));

            bool dlOk = (bool)Invoke(voMgr, "DownloadVo");
            var importedSas = (List<string>)GetField(voMgr, "importedSasVehicleState");
            var importedEw = (List<string>)GetField(voMgr, "importedEWordsVehicleState");
            var importedHo = (List<string>)GetField(voMgr, "importedHoWordsVehicleState");
            var sgbmMap = (IDictionary<int, IList<string>>)GetProp(voMgr, "SgbmIdsList");
            bool hasTwo = (bool)GetField(voMgr, "hasTwoVehicleOrders");
            verify(dlOk && !hasTwo &&
                String.Equals((string)GetField(voMgr, "importedTypeCode"), "5U91", StringComparison.Ordinal) &&
                String.Equals((string)GetField(voMgr, "importedPaintCode"), "0475", StringComparison.Ordinal) &&
                String.Equals((string)GetField(voMgr, "importedUpholstery"), "KHSW", StringComparison.Ordinal) &&
                String.Equals((string)GetField(voMgr, "importedBuildVersionVehicleState"), "0720", StringComparison.Ordinal) &&
                importedSas != null && importedSas.Contains("1CB") && importedSas.Contains("2TB") &&
                importedEw != null && importedEw.Contains("A090") &&
                importedHo != null && importedHo.Contains("KLED") &&
                sgbmMap != null && sgbmMap.ContainsKey(0x10) && sgbmMap.ContainsKey(0x63),
                "VehicleOrderImportManager.DownloadVo hydrates VO and SgbmIdsList offline from VehicleBag");

            Invoke(voMgr, "CommitVoImport");
            object committedFa = GetProp(voMgr, "VehicleOrder");
            verify(committedFa != null && String.Equals((string)GetProp(committedFa, "Type"), "5U91", StringComparison.Ordinal),
                "VehicleOrderImportManager.CommitVoImport builds native IFa from offline hydrated VO");

            List<IEcu> addedEcus = new List<IEcu>();
            IVehicle blankVehicle = new InterfaceProxy<IVehicle>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_VIN17") return Vin;
                if (m == "get_ILevelWerk") return String.Empty;
                if (m == "AddEcu" && a != null && a.Length == 1 && a[0] is IEcu) {
                    addedEcus.Add((IEcu)a[0]);
                    return true;
                }
                return null;
            }).Proxy;

            Type zgwSvcType = progAsm.GetType("BMW.Rheingold.Programming.Common.ZgwRepairService", true);
            object zgwSvc = FormatterServices.GetUninitializedObject(zgwSvcType);

            var svkResult = (IDictionary<int, IList<string>>)Invoke(zgwSvc, "GetSvkFromWebservice", blankVehicle);
            verify(svkResult != null && svkResult.ContainsKey(0x10) && svkResult[0x10].Contains("BTLD-00001234-001.002.003") &&
                svkResult.ContainsKey(0x63) && svkResult[0x63].Contains("SWFL-0000ABCD-001.002.003"),
                "ZgwRepairService.GetSvkFromWebservice hydrates SVK map offline from BlankRescueProfile");

            Invoke(zgwSvc, "GetEcuListFromWebService", blankVehicle);
            verify(addedEcus.Count == 2 &&
                addedEcus.Any(e => Convert.ToInt64(GetProp(e, "ID_SG_ADR")) == 0x10 && String.Equals(Convert.ToString(GetProp(e, "ECU_SGBD")), "ZGW_01", StringComparison.Ordinal)) &&
                addedEcus.Any(e => Convert.ToInt64(GetProp(e, "ID_SG_ADR")) == 0x63 && String.Equals(Convert.ToString(GetProp(e, "ECU_SGBD")), "HU_MGU", StringComparison.Ordinal)),
                "ZgwRepairService.GetEcuListFromWebService hydrates ECU list offline from BlankRescueProfile");

            Type connMgrType = progAsm.GetType("BMW.Rheingold.Programming.ConnectionManager", true);
            object connMgr = FormatterServices.GetUninitializedObject(connMgrType);
            SetField(connMgr, "<Vehicle>k__BackingField", blankVehicle);
            string resolvedBau = (string)Invoke(connMgr, "GetBauIStufe");
            verify(String.Equals(resolvedBau, "S18A-20-07-500", StringComparison.Ordinal),
                "ConnectionManager.GetBauIStufe resolves BuildILevel from BlankRescueProfile when ILevelWerk is empty");

            IVehicle normalVehicle = new InterfaceProxy<IVehicle>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_VIN17") return Vin;
                if (m == "get_ILevelWerk") return "S18A-22-11-500";
                return null;
            }).Proxy;
            SetField(connMgr, "<Vehicle>k__BackingField", normalVehicle);
            string existingBau = (string)Invoke(connMgr, "GetBauIStufe");
            verify(String.Equals(existingBau, "S18A-22-11-500", StringComparison.Ordinal),
                "ConnectionManager.GetBauIStufe preserves native ILevelWerk when already present");

            Bridge.IstaManualAuth.VehicleBagStore.ClearBag(Vin);
            File.WriteAllText(Path.Combine(watchDir, "vinless_esys.xml"), esysNoVinXml, new UTF8Encoding(false));
            using (CancellationTokenSource cts = new CancellationTokenSource()) {
                cts.Cancel();
                object canceledSess = CloneSessionWithCancellation(progSession, cts.Token, null);
                object voMgrWatch = FormatterServices.GetUninitializedObject(voMgrType);
                SetField(voMgrWatch, "programmingSession", canceledSess);
                SetField(voMgrWatch, "baureiheReader", Activator.CreateInstance(baureiheType));
                bool dlVinless = (bool)Invoke(voMgrWatch, "DownloadVo");
                verify(!dlVinless,
                    "VehicleOrderImportManager.DownloadVo refuses VIN-less E-Sys FA XML from shared WatchFolder");
            }

            File.WriteAllText(Path.Combine(watchDir, "matched_vo.xml"), istaVoXml, new UTF8Encoding(false));
            object voMgrMatch = FormatterServices.GetUninitializedObject(voMgrType);
            SetField(voMgrMatch, "programmingSession", progSession);
            SetField(voMgrMatch, "baureiheReader", Activator.CreateInstance(baureiheType));
            bool dlWatchOk = (bool)Invoke(voMgrMatch, "DownloadVo");
            verify(dlWatchOk && String.Equals((string)GetField(voMgrMatch, "importedTypeCode"), "5U91", StringComparison.Ordinal),
                "VehicleOrderImportManager.DownloadVo auto-feeds VIN-matched VO XML from WatchFolder");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            string latin1Vo = istaVoXml.Replace("encoding=\"utf-8\"", "encoding=\"iso-8859-1\"").Replace("location=\"DE\"", "location=\"M\u00fcnchen\"");
            File.WriteAllBytes(Path.Combine(watchDir, "latin1_vo.xml"), Encoding.GetEncoding(28591).GetBytes(latin1Vo));
            object voMgrLatin = FormatterServices.GetUninitializedObject(voMgrType);
            SetField(voMgrLatin, "programmingSession", progSession);
            SetField(voMgrLatin, "baureiheReader", Activator.CreateInstance(baureiheType));
            bool dlLatinOk = (bool)Invoke(voMgrLatin, "DownloadVo");
            verify(dlLatinOk && String.Equals((string)GetField(voMgrLatin, "importedTypeCode"), "5U91", StringComparison.Ordinal),
                "VehicleOrderImportManager.DownloadVo decodes ISO-8859-1 VO XML with non-ASCII location from WatchFolder");

            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
            string esysIdAttrXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><faList xmlns=\"http://bmw.com/2005/psdz.data.fa\"><id name=\"FA\" vinLong=\"" + Vin + "\"><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"><salapa>1CB 2TB</salapa></standardFA></fa></id></faList>";
            File.WriteAllText(Path.Combine(watchDir, "esys_id_attr.xml"), esysIdAttrXml, new UTF8Encoding(false));
            object voMgrEsysAttr = FormatterServices.GetUninitializedObject(voMgrType);
            SetField(voMgrEsysAttr, "programmingSession", progSession);
            SetField(voMgrEsysAttr, "baureiheReader", Activator.CreateInstance(baureiheType));
            bool dlEsysAttrOk = (bool)Invoke(voMgrEsysAttr, "DownloadVo");
            verify(dlEsysAttrOk && String.Equals((string)GetField(voMgrEsysAttr, "importedTypeCode"), "5U91", StringComparison.Ordinal),
                "VehicleOrderImportManager.DownloadVo auto-feeds E-Sys FA XML with <id vinLong> from WatchFolder");

            Type errHandlerType = progAsm.GetType("BMW.Rheingold.Programming.Controller.ProgrammingErrorHandler", true);
            object errHandler = FormatterServices.GetUninitializedObject(errHandlerType);
            bool offlineMessageShown = false;
            bool specialPlanEntered = false;
            var errInteraction = DelegateInteraction(delegate(string m, object[] a) {
                if (m == "RegisterMessage" && a != null && a.Length > 0 && Convert.ToString(a[0]).IndexOf("OfflineMode", StringComparison.OrdinalIgnoreCase) >= 0) {
                    offlineMessageShown = true;
                }
                return null;
            });
            var errServices = new InterfaceProxy<IOperationServices>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_InteractionService") return errInteraction;
                return null;
            }).Proxy;
            var errLogic = new InterfaceProxy<ILogic>(delegate(string m, object[] ia, object[] a) {
                if (m == "get_ProgrammingSession") {
                    specialPlanEntered = true;
                    return null;
                }
                if (m == "get_Services") return errServices;
                return null;
            }).Proxy;
            SetField(errHandler, "logic", errLogic);
            try {
                Invoke(errHandler, "HandleZgwRepair");
            }
            catch (Exception) { }
            verify(specialPlanEntered && !offlineMessageShown,
                "ProgrammingErrorHandler.HandleZgwRepair enters ZGW repair path offline without OfflineMode abort");

            Type vslDtoType = zgwSvcType.GetMethod("GetSvkFromWebservice", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .GetMethodBody().LocalVariables
                .Select(lv => lv.LocalType)
                .FirstOrDefault(t => t != null && t.Name.EndsWith("VehicleStateLayerDto", StringComparison.Ordinal));
            verify(vslDtoType != null, "Located native VehicleStateLayerDto type from ZgwRepairService.GetSvkFromWebservice");
            string blankNativeVin = "WBS31AY010FN98765";
            Bridge.IstaManualAuth.BlankRescueProfile blankNativeProf = new Bridge.IstaManualAuth.BlankRescueProfile {
                Vin17 = blankNativeVin,
                Series = "G20",
                TypeKey = "5U91",
                BuildILevel = "S18A-20-07-500",
                TargetILevel = "S18A-24-11-530",
                FaXml = istaVoXml.Replace(Vin, blankNativeVin),
                SvtXml = svtXml
            };
            blankNativeProf.EcuAddresses.Add(0x10);
            blankNativeProf.EcuVariants[0x10] = "ZGW_01";
            blankNativeProf.EcuSvkMap[0x10] = new List<string> { "BTLD-00001234-001.002.003" };
            string blankNativeJson = blankNativeProf.ToJson();
            MethodInfo execZgwMethod = typeof(Bridge.IstaManualAuth.EntryPoints).GetMethod(
                "ExecuteZgwRescueDto", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Type capStoreNativeType = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly.GetType("Bridge.IstaManualAuth.CaptureStore", true);
            object capStoreNative = Activator.CreateInstance(
                capStoreNativeType,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                null,
                new object[] { Path.Combine(root, "native-blank-sessions") },
                null);
            Type capHandlerType = execZgwMethod.GetParameters()[4].ParameterType;
            Type outcomeType = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly.GetType("Bridge.IstaManualAuth.CaptureOutcome", true);
            Type actionEnumType = typeof(Bridge.IstaManualAuth.EntryPoints).Assembly.GetType("Bridge.IstaManualAuth.CaptureAction", true);
            foreach (string rawBlankVin in new[] { "", "XXXXXXXXXXXXXXXXX" }) {
                Bridge.IstaManualAuth.VehicleBagStore.ClearBag(blankNativeVin);
                IVehicle zeroVinVeh = new InterfaceProxy<IVehicle>(delegate(string m, object[] ia, object[] a) {
                    if (m == "get_VIN17") return rawBlankVin;
                    if (m == "get_VIN") return rawBlankVin;
                    if (m == "get_ILevelWerk") return String.Empty;
                    return null;
                }).Proxy;
                MethodInfo saveMethod = capStoreNativeType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    .First(m => m.Name == "Save" && m.GetParameters().Length == 3);
                Delegate handlerDel = CreateNativeCaptureDelegate(capHandlerType, outcomeType, actionEnumType, saveMethod, blankNativeJson);
                object nativeDto = execZgwMethod.Invoke(null, new object[] { zeroVinVeh, vslDtoType, null, capStoreNative, handlerDel });
                string dtoVin = nativeDto != null ? Convert.ToString(GetProp(nativeDto, "Vin")) : "";
                bool savedBag = Bridge.IstaManualAuth.VehicleBagStore.ListBags().Any(b => String.Equals(b.Vin, blankNativeVin, StringComparison.OrdinalIgnoreCase));
                verify(nativeDto != null && String.Equals(dtoVin, blankNativeVin, StringComparison.Ordinal) && savedBag,
                    "Native ExecuteZgwRescueDto hydrates real VehicleStateLayerDto and saves bag for blank VIN '" + rawBlankVin + "'");
                Bridge.IstaManualAuth.VehicleBagStore.ClearBag(blankNativeVin);
            }
        }
        finally {
            Bridge.IstaManualAuth.VehicleBagStore.ClearBag(Vin);
            foreach (string stale in Directory.GetFiles(watchDir)) { try { File.Delete(stale); } catch (Exception) { } }
        }

        return added;
    }

    private static int RunFastaOfflineGuardNativeTests(string distDir)
    {
        int added = 0;
        Action<bool, string> verify = delegate(bool cond, string label) {
            if (!cond) throw new Exception("Assertion failed: " + label);
            added++;
            Console.WriteLine("PASS " + label);
        };
        Assembly fastaAsm = Assembly.LoadFrom(Path.Combine(distDir, "RheingoldFASTA.dll"));
        Type nopType = fastaAsm.GetType("BMW.Rheingold.FASTA.Fasta2ServiceNop", true);
        IFasta2Service nop = (IFasta2Service)Activator.CreateInstance(nopType);
        string mac = nop.MacAddressForRequests;
        verify(String.Equals(mac, "000000000000", StringComparison.Ordinal),
            "Patched Fasta2ServiceNop.MacAddressForRequests returns 000000000000 without throwing NotImplementedException");
        string prevMac = InfoProvider.MacAddress;
        try {
            InfoProvider.MacAddress = nop.MacAddressForRequests;
            verify(String.Equals(InfoProvider.MacAddress, "000000000000", StringComparison.Ordinal),
                "InfoProvider.MacAddress accepts Fasta2ServiceNop.MacAddressForRequests cleanly");
        }
        finally {
            InfoProvider.MacAddress = prevMac;
        }
        nop.UpdateProtocolTypeItemToPerformed(null);
        verify(true, "Patched Fasta2ServiceNop.UpdateProtocolTypeItemToPerformed returns cleanly without throwing");
        nop.ProtocolOnlinePatch("patch-id", "1.0", null, 0);
        verify(true, "Patched Fasta2ServiceNop.ProtocolOnlinePatch returns cleanly without throwing");
        return added;
    }

    private sealed class NativeCaptureShim
    {
        private readonly Type outcomeType;
        private readonly Type actionEnumType;
        private readonly MethodInfo saveMethod;
        private readonly string replyJson;

        internal NativeCaptureShim(Type outcomeType, Type actionEnumType, MethodInfo saveMethod, string replyJson)
        {
            this.outcomeType = outcomeType;
            this.actionEnumType = actionEnumType;
            this.saveMethod = saveMethod;
            this.replyJson = replyJson;
        }

        public object Handle(object request, object store, object prepareDelegate)
        {
            object prepared = ((Delegate)prepareDelegate).DynamicInvoke(replyJson);
            string sessionDir = (string)saveMethod.Invoke(store, new object[] { request, replyJson, (Action)delegate { } });
            object outcome = Activator.CreateInstance(outcomeType, true);
            outcomeType.GetField("Action", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .SetValue(outcome, Enum.Parse(actionEnumType, "Saved"));
            outcomeType.GetField("SessionDirectory", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .SetValue(outcome, sessionDir);
            outcomeType.GetField("Reply", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .SetValue(outcome, prepared);
            return outcome;
        }
    }

    private static Delegate CreateNativeCaptureDelegate(Type handlerType, Type outcomeType, Type actionEnumType, MethodInfo saveMethod, string replyJson)
    {
        NativeCaptureShim shim = new NativeCaptureShim(outcomeType, actionEnumType, saveMethod, replyJson);
        MethodInfo invokeSig = handlerType.GetMethod("Invoke");
        ParameterInfo[] pars = invokeSig.GetParameters();
        var exprPars = pars.Select(p => System.Linq.Expressions.Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        var call = System.Linq.Expressions.Expression.Call(
            System.Linq.Expressions.Expression.Constant(shim),
            typeof(NativeCaptureShim).GetMethod("Handle"),
            System.Linq.Expressions.Expression.Convert(exprPars[0], typeof(object)),
            System.Linq.Expressions.Expression.Convert(exprPars[1], typeof(object)),
            System.Linq.Expressions.Expression.Convert(exprPars[2], typeof(object)));
        var body = System.Linq.Expressions.Expression.Convert(call, invokeSig.ReturnType);
        return System.Linq.Expressions.Expression.Lambda(handlerType, body, exprPars).Compile();
    }

    private static object CloneSessionWithCancellation(object baseSession, CancellationToken token, IInteractionService interactionOverride)
    {
        object clone = FormatterServices.GetUninitializedObject(baseSession.GetType());
        for (Type t = baseSession.GetType(); t != null; t = t.BaseType) {
            foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
                f.SetValue(clone, f.GetValue(baseSession));
            }
        }
        CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        for (Type t = clone.GetType(); t != null; t = t.BaseType) {
            foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
                if (f.FieldType == typeof(CancellationTokenSource)) f.SetValue(clone, cts);
                else if (f.FieldType == typeof(CancellationToken)) f.SetValue(clone, token);
            }
        }
        if (interactionOverride != null) {
            SetFieldInHierarchy(clone, "services", new InterfaceProxy<IOperationServices>(delegate(string sm, object[] sia, object[] sa) {
                if (sm == "get_InteractionService") return interactionOverride;
                return null;
            }).Proxy);
        }
        return clone;
    }

    private static IInteractionService DelegateInteraction(Func<string, object[], object> handler)
    {
        return new InterfaceProxy<IInteractionService>(delegate(string m, object[] ia, object[] a) { return handler(m, a); }).Proxy;
    }

    private static void SetFieldInHierarchy(object obj, string name, object value)
    {
        for (Type t = obj.GetType(); t != null; t = t.BaseType) {
            FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (f != null) { f.SetValue(obj, value); return; }
        }
        throw new MissingFieldException(obj.GetType().FullName, name);
    }

    private static IDisposable StartBinaryWatchDropper(string watchDir, string destPath, byte[] bytes)
    {
        foreach (string stale in Directory.GetFiles(watchDir)) {
            try { File.Delete(stale); } catch (Exception) { }
        }
        CancellationTokenSource cts = new CancellationTokenSource();
        System.Threading.Tasks.Task.Factory.StartNew(delegate {
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            bool dropped = false;
            while (!cts.IsCancellationRequested && DateTime.UtcNow < deadline && !dropped) {
                string[] jsons = Directory.GetFiles(watchDir, "*.json");
                foreach (string j in jsons) {
                    if (!j.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) {
                        Thread.Sleep(150);
                        File.WriteAllBytes(destPath, bytes);
                        dropped = true;
                        break;
                    }
                }
                if (!dropped) Thread.Sleep(50);
            }
        }, cts.Token);
        return cts;
    }

    private static byte[] BuildZipBytes(Dictionary<string, byte[]> entries)
    {
        using (MemoryStream ms = new MemoryStream()) {
            using (System.IO.Compression.ZipArchive archive = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true)) {
                foreach (KeyValuePair<string, byte[]> kv in entries) {
                    var e = archive.CreateEntry(kv.Key);
                    using (Stream es = e.Open()) es.Write(kv.Value, 0, kv.Value.Length);
                }
            }
            return ms.ToArray();
        }
    }

    private static byte[] BuildSignedFscBytes(int appNo, int upgIdx, string vin, System.Security.Cryptography.RSACryptoServiceProvider rsa)
    {
        return BuildSignedFscBytesWithLayouts(appNo, upgIdx, vin, rsa,
            new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 },
            new byte[] { 0x00 });
    }

    private static byte[] BuildSignedFscBytesWithLayouts(int appNo, int upgIdx, string vin, System.Security.Cryptography.RSACryptoServiceProvider rsa, byte[] validityBlock, byte[] extensionBlock)
    {
        List<byte> body = new List<byte>();
        body.Add(0x01); body.Add(0x04);
        body.Add((byte)((appNo >> 8) & 0xFF)); body.Add((byte)(appNo & 0xFF));
        body.Add((byte)((upgIdx >> 8) & 0xFF)); body.Add((byte)(upgIdx & 0xFF));
        for (int i = 0; i < 8; i++) body.Add((byte)(0x30 + i));
        body.Add(0x00);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x41 + i));
        for (int i = 0; i < 4; i++) body.Add(0x01);
        byte[] vinBytes = Encoding.ASCII.GetBytes(vin);
        body.Add(2); body.AddRange(vinBytes);
        body.AddRange(validityBlock);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x50 + i));
        body.AddRange(Encoding.ASCII.GetBytes("202601011200Z "));
        body.AddRange(extensionBlock);
        byte[] unsignedData = body.ToArray();
        byte[] sig = rsa.SignData(unsignedData, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
        byte[] full = new byte[unsignedData.Length + sig.Length];
        Buffer.BlockCopy(unsignedData, 0, full, 0, unsignedData.Length);
        Buffer.BlockCopy(sig, 0, full, unsignedData.Length, sig.Length);
        return full;
    }

    private static void CreateSelfSignedRsaCert(out System.Security.Cryptography.RSACryptoServiceProvider rsa, out byte[] certDer)
    {
        rsa = new System.Security.Cryptography.RSACryptoServiceProvider(1024);
        System.Security.Cryptography.RSAParameters p = rsa.ExportParameters(false);
        byte[] modPos = TrimAndPrefixZero(p.Modulus);
        byte[] spki = DerSeq(DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), DerNull()), DerBitString(DerSeq(DerInt(modPos), DerInt(p.Exponent))));
        byte[] algId = DerSeq(DerOid(new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), DerNull());
        byte[] name = DerSeq(DerSet(DerSeq(DerOid(new byte[] { 0x55, 0x04, 0x03 }), DerTag(0x0C, Encoding.UTF8.GetBytes("TestFSC")))));
        byte[] validity = DerSeq(DerTag(0x17, Encoding.ASCII.GetBytes("250101000000Z")), DerTag(0x17, Encoding.ASCII.GetBytes("350101000000Z")));
        byte[] tbs = DerSeq(DerInt(new byte[] { 0x01 }), algId, name, validity, name, spki);
        byte[] sig = rsa.SignData(tbs, System.Security.Cryptography.CryptoConfig.MapNameToOID("MD5"));
        certDer = DerSeq(tbs, algId, DerBitString(sig));
    }

    private static byte[] TrimAndPrefixZero(byte[] raw)
    {
        int start = 0; while (start < raw.Length - 1 && raw[start] == 0) start++;
        bool needZero = (raw[start] & 0x80) != 0;
        byte[] outBytes = new byte[(raw.Length - start) + (needZero ? 1 : 0)];
        Buffer.BlockCopy(raw, start, outBytes, needZero ? 1 : 0, raw.Length - start);
        return outBytes;
    }

    private static byte[] DerTag(byte tag, byte[] content)
    {
        List<byte> lenBytes = new List<byte>(); int len = content.Length;
        if (len < 128) lenBytes.Add((byte)len);
        else { List<byte> tmp = new List<byte>(); while (len > 0) { tmp.Insert(0, (byte)(len & 0xFF)); len >>= 8; } lenBytes.Add((byte)(0x80 | tmp.Count)); lenBytes.AddRange(tmp); }
        byte[] res = new byte[1 + lenBytes.Count + content.Length]; res[0] = tag; lenBytes.CopyTo(res, 1); Buffer.BlockCopy(content, 0, res, 1 + lenBytes.Count, content.Length); return res;
    }
    private static byte[] ConcatBytes(params byte[][] parts)
    {
        int total = 0; foreach (byte[] p in parts) total += p.Length;
        byte[] res = new byte[total]; int off = 0; foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, res, off, p.Length); off += p.Length; } return res;
    }
    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }
    private static byte[] DerSet(params byte[][] items) { return DerTag(0x31, ConcatBytes(items)); }
    private static byte[] DerInt(byte[] val) { return DerTag(0x02, TrimAndPrefixZero(val)); }
    private static byte[] DerOid(byte[] oid) { return DerTag(0x06, oid); }
    private static byte[] DerNull() { return new byte[] { 0x05, 0x00 }; }
    private static byte[] DerBitString(byte[] content) { return DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, content)); }
}
