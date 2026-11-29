using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Bridge.IstaManualAuth;
using Newtonsoft.Json.Linq;

internal static class CoreTests
{
    private static int count;
    private static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        count++;
        Console.WriteLine("PASS " + label);
    }
    private static void Throws<T>(Action action, string label) where T : Exception
    {
        try { action(); } catch (T) { Check(true, label); return; }
        throw new Exception("Expected " + typeof(T).Name + ": " + label);
    }
    private static bool Equal(byte[] first, byte[] second)
    {
        return Convert.ToBase64String(first) == Convert.ToBase64String(second);
    }
    private static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "IstaManualAuthTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        WorkbenchStorage.OverrideRootForTest = Path.Combine(root, "workbench");
        try {
            count += NativeRequestTest.Run();
            string json = "{\"VIN17\":\"TEST0000000000000\",\"request\":\"synthetic\"}\r\n";
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] bytes = new byte[body.Length + 3];
            bytes[0]=239; bytes[1]=187; bytes[2]=191; Buffer.BlockCopy(body,0,bytes,3,body.Length);
            string nativeFile = Path.Combine(root,"native.json"); File.WriteAllBytes(nativeFile,bytes);
            AuthRequest request = AuthRequest.FromTokenFile(nativeFile);
            Check(request.Payload == json && request.Vin == "TEST0000000000000", "native JSON read without BOM in QR text");
            string export = Path.Combine(root,"export.json"); CaptureStore.ExportRequest(request,export);
            Check(Equal(bytes,File.ReadAllBytes(export)), "export preserves native bytes including BOM and CRLF");
            CaptureStore store = new CaptureStore(Path.Combine(root,"sessions"));
            string reply = "  示例 +/= \r\nline-2\n终行  ";
            string session = store.Save(request,reply);
            byte[] entropy;
            using (SHA256 sha = SHA256.Create()) entropy=sha.ComputeHash(Encoding.UTF8.GetBytes("Bridge.IstaManualAuth.Reply.v3\n"+request.RequestId+"\n"+request.RequestSha256));
            byte[] ciphertext = File.ReadAllBytes(Path.Combine(session,"reply.dpapi"));
            byte[] clear = ProtectedData.Unprotect(ciphertext,entropy,DataProtectionScope.CurrentUser);
            Check(Encoding.UTF8.GetString(clear)==reply,"manual reply retains whitespace, Unicode and line endings");
            Array.Clear(clear,0,clear.Length);
            Check(!Equal(ciphertext,Encoding.UTF8.GetBytes(reply)), "reply saved encrypted");
            Check(Equal(bytes,File.ReadAllBytes(Path.Combine(session,"request.json"))),"session request retains native bytes");
            JObject metadata=JObject.Parse(File.ReadAllText(Path.Combine(session,"session.json")));
            Check((bool)metadata["authenticationCompleted"]==false && (string)metadata["replyProtection"]=="DPAPI.CurrentUser", "collected reply does not authorize operation");
            byte[] wrong=(byte[])entropy.Clone(); wrong[0]^=1;
            Throws<CryptographicException>(delegate { ProtectedData.Unprotect(ciphertext,wrong,DataProtectionScope.CurrentUser); },"reply bound to original request");
            Throws<IOException>(delegate { store.Save(request,reply); },"duplicate session cannot overwrite saved reply");
            Throws<InvalidOperationException>(delegate { store.Save(request," \r\n "); },"empty reply rejected");
            Check(store.ReadReply(request,session)==reply,"DPAPI read preserves complete reply");
            JObject changed=(JObject)metadata.DeepClone();changed["requestId"]=Guid.NewGuid().ToString("N");
            File.WriteAllText(Path.Combine(session,"session.json"),changed.ToString());
            Throws<InvalidOperationException>(delegate {store.ReadReply(request,session);},"metadata cannot select another request");
            File.WriteAllText(Path.Combine(session,"session.json"),metadata.ToString());
            request.PayloadBytes[0]^=1;
            Throws<InvalidOperationException>(delegate {store.ReadReply(request,session);},"in-memory request mutation is rejected");
            request.PayloadBytes[0]^=1;
            Throws<InvalidOperationException>(delegate { AuthRequest.FromSec4Diag(new object()); },"unexpected request model rejected");
            File.WriteAllText(nativeFile,"not-json");
            Throws<FormatException>(delegate { AuthRequest.FromTokenFile(nativeFile); },"malformed token request rejected");
            Check(EntryPoints.CaptureTokenFile("nonexistent","nonexistent",null,true)==null,"background token export skips popup and payload access");
            Throws<TimeoutException>(delegate { EntryPoints.Collect(request,store,delegate(string text) {return null;},
                delegate(AuthRequest input,CaptureStore target,Func<string,PreparedReply> prepare) {return new CaptureOutcome {Action=CaptureAction.TimedOut};}); },
                "expired reply reports timeout instead of user cancellation");
            foreach (bool cancelled in new[] {false,true}) {
                AuthRequest aborted = AuthRequest.Create("SecureToken",json,bytes,"TEST0000000000000","request.json");
                string abortedDirectory = Path.Combine(root,"sessions",aborted.RequestId);
                Action save = delegate {store.Save(aborted,reply,delegate {
                    Check(File.Exists(Path.Combine(abortedDirectory,"request.json")) &&
                        File.Exists(Path.Combine(abortedDirectory,"reply.dpapi")) && File.Exists(Path.Combine(abortedDirectory,"session.json")),
                        "commit validation runs after all reply files are written; cancelled="+cancelled);
                    if(cancelled) throw new OperationCanceledException();
                    throw new TimeoutException();
                });};
                if(cancelled) Throws<OperationCanceledException>(save,"save preserves cancellation at commit");
                else Throws<TimeoutException>(save,"save preserves timeout at commit");
                Check(!Directory.Exists(abortedDirectory),"aborted commit removes its complete reply session; cancelled="+cancelled);
            }

            Throws<JsonFormatException>(delegate { StrictJson.ParseObject("{\"a\":\"\\u 041\"}"); }, "StrictJson rejects whitespace in unicode escape");

            string badZip = Path.Combine(root, "corrupt.zip");
            File.WriteAllBytes(badZip, new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF, 0x00 });
            Throws<InvalidDataException>(delegate { ReplyFileLoader.LoadCandidateTexts(badZip); }, "corrupt ZIP throws InvalidDataException directly");

            string overEntriesZip = Path.Combine(root, "many-entries.zip");
            using (FileStream zfs = File.Create(overEntriesZip))
            using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
                for (int i = 0; i < 33; i++) {
                    ZipArchiveEntry e = za.CreateEntry("item_" + i + ".json");
                    using (Stream es = e.Open()) { byte[] d = Encoding.UTF8.GetBytes("{}"); es.Write(d, 0, d.Length); }
                }
            }
            bool tooManyOk = false;
            try { ReplyFileLoader.LoadCandidateTexts(overEntriesZip); }
            catch (InvalidOperationException ex) { tooManyOk = ex.Message == Strings.Get("ErrZipTooManyFiles"); }
            Check(tooManyOk, "ZIP exceeding 32 JSON candidates throws ErrZipTooManyFiles");

            string emptyJsonPlusValidZip = Path.Combine(root, "empty-json-plus-valid.zip");
            using (FileStream zfs = File.Create(emptyJsonPlusValidZip))
            using (ZipArchive za = new ZipArchive(zfs, ZipArchiveMode.Create)) {
                za.CreateEntry("empty.json");
                ZipArchiveEntry good = za.CreateEntry("valid.json");
                using (Stream es = good.Open()) { byte[] d = Encoding.UTF8.GetBytes("{\"ok\":true}"); es.Write(d, 0, d.Length); }
            }
            string[] zipTexts = ReplyFileLoader.LoadCandidateTexts(emptyJsonPlusValidZip);
            Check(zipTexts.Length == 1 && zipTexts[0] == "{\"ok\":true}", "ZIP skips empty .json entries and returns valid JSON candidates");

            string watchDir = Path.Combine(root, "watch-safe");
            Directory.CreateDirectory(watchDir);
            File.WriteAllBytes(Path.Combine(watchDir, "bad-before-start.zip"), new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14 });
            using (WatchFolderMonitor mon = new WatchFolderMonitor(watchDir, request, false, delegate { })) {
                File.WriteAllBytes(Path.Combine(watchDir, "corrupt-live.zip"), new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF });
                File.WriteAllBytes(Path.Combine(watchDir, "bad-utf8.json"), new byte[] { 0xFF, 0xFE, 0x00 });
                mon.ScanNow();
            }
            Check(true, "WatchFolderMonitor absorbs corrupt zip and invalid UTF-8 without escaping thread exceptions");

            string stressWatchDir = Path.Combine(root, "watch-stress");
            Directory.CreateDirectory(stressWatchDir);
            for (int s = 0; s < 25; s++) {
                using (WatchFolderMonitor mon = new WatchFolderMonitor(stressWatchDir, request, false, delegate { })) {
                    File.WriteAllBytes(Path.Combine(stressWatchDir, "item_" + s + ".zip"), new byte[] { 0x50, 0x4B, 0x03, 0x04, 0xFF });
                    mon.ScanNow();
                }
            }
            Check(true, "WatchFolderMonitor.Dispose does not deadlock under concurrent FileSystemWatcher events");

            string junctionTarget = Path.Combine(root, "junc-target");
            string junctionPath = Path.Combine(root, "junc-link");
            Directory.CreateDirectory(junctionTarget);
            System.Diagnostics.ProcessStartInfo jpsi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junctionPath + "\" \"" + junctionTarget + "\"") { CreateNoWindow = true, UseShellExecute = false };
            using (System.Diagnostics.Process jp = System.Diagnostics.Process.Start(jpsi)) { jp.WaitForExit(); }
            Throws<IOException>(delegate { using (new WatchFolderMonitor(junctionPath, request, false, delegate { })) { } }, "WatchFolderMonitor rejects directory reparse points");
            Throws<IOException>(delegate { CaptureStore.ExportRequest(request, Path.Combine(junctionPath, "exported.json")); }, "CaptureStore.ExportRequest rejects reparse point ancestor directories");

            string kdsReqJson = "{\"vin17\":\"TEST0000000000000\",\"flow\":\"KdsOffline\"}";
            AuthRequest kdsReq = AuthRequest.Create("KdsOffline", kdsReqJson, Encoding.UTF8.GetBytes(kdsReqJson), "TEST0000000000000", "KdsRequest.json");
            string kdsWatchDir = Path.Combine(root, "kds-echo");
            Directory.CreateDirectory(kdsWatchDir);
            int kdsHits = 0;
            using (WatchFolderMonitor mon = new WatchFolderMonitor(kdsWatchDir, kdsReq, false, delegate { kdsHits++; })) {
                File.WriteAllText(Path.Combine(kdsWatchDir, "KdsRequest_copy.json"), kdsReqJson, new UTF8Encoding(false));
                mon.ScanNow();
                System.Threading.Thread.Sleep(200);
            }
            Check(kdsHits == 0, "WatchFolderMonitor ignores KdsRequest.json self-echo for KdsOffline");

            string kdsIsolateDir = Path.Combine(root, "kds-isolate");
            string kdsStageDir = Path.Combine(root, "kds-stage");
            Directory.CreateDirectory(kdsIsolateDir);
            Directory.CreateDirectory(kdsStageDir);
            object isoLock = new object();
            System.Collections.Generic.List<string[]> isolatedBatches = new System.Collections.Generic.List<string[]>();
            using (WatchFolderMonitor monIso = new WatchFolderMonitor(kdsIsolateDir, kdsReq, false, delegate(string[] c) { lock (isoLock) { isolatedBatches.Add(c); System.Threading.Monitor.PulseAll(isoLock); } })) {
                int isoSeen;
                lock (isoLock) { isoSeen = isolatedBatches.Count; }
                File.WriteAllText(Path.Combine(kdsStageDir, "00_wrong_vin.json"), "{\"VIN17\":\"WRONGVIN000000000\",\"MessageFormatVersion\":2,\"Token\":\"bad\"}", new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "00_wrong_vin.json"), Path.Combine(kdsIsolateDir, "00_wrong_vin.json"));
                monIso.ScanNow();
                lock (isoLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (isolatedBatches.Count <= isoSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(isoLock, 100); isoSeen = isolatedBatches.Count; }

                File.WriteAllText(Path.Combine(kdsStageDir, "KdsId_0x12_response.json"), "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Token\":\"ok1\"}", new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "KdsId_0x12_response.json"), Path.Combine(kdsIsolateDir, "KdsId_0x12_response.json"));
                monIso.ScanNow();
                lock (isoLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (isolatedBatches.Count <= isoSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(isoLock, 100); isoSeen = isolatedBatches.Count; }

                File.WriteAllText(Path.Combine(kdsStageDir, "01_middle_bad.json"), "{\"VIN17\":\"TEST0000000000000\",\"flow\":\"KdsOffline\"}", new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "01_middle_bad.json"), Path.Combine(kdsIsolateDir, "01_middle_bad.json"));
                monIso.ScanNow();
                string midBadPayload;
                lock (isoLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (isolatedBatches.Count <= isoSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(isoLock, 100); midBadPayload = isolatedBatches.Count > isoSeen ? isolatedBatches[isolatedBatches.Count - 1][0] : ""; isoSeen = isolatedBatches.Count; }

                File.WriteAllText(Path.Combine(kdsStageDir, "KdsId_0x40_response.json"), "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Token\":\"ok2\"}", new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "KdsId_0x40_response.json"), Path.Combine(kdsIsolateDir, "KdsId_0x40_response.json"));
                monIso.ScanNow();
                string finalIsoPayload;
                lock (isoLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (isolatedBatches.Count <= isoSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(isoLock, 100); finalIsoPayload = isolatedBatches.Count > isoSeen ? isolatedBatches[isolatedBatches.Count - 1][0] : ""; }

                Check(midBadPayload.Contains("01_middle_bad.json") &&
                      !midBadPayload.Contains("KdsId_0x12_response.json") &&
                      !finalIsoPayload.Contains("00_wrong_vin.json") &&
                      !finalIsoPayload.Contains("01_middle_bad.json") &&
                      finalIsoPayload.Contains("KdsId_0x12_response.json") &&
                      finalIsoPayload.Contains("KdsId_0x40_response.json"),
                    "WatchFolderMonitor quarantines rejected KdsOffline JSON before and between valid ECU drops without poisoning future bundles");
            }

            string kdsDedupDir = Path.Combine(root, "kds-dedup");
            Directory.CreateDirectory(kdsDedupDir);
            object dedupLock = new object();
            System.Collections.Generic.List<string[]> dedupBatches = new System.Collections.Generic.List<string[]>();
            using (WatchFolderMonitor monDedup = new WatchFolderMonitor(kdsDedupDir, kdsReq, false, delegate(string[] c) { lock (dedupLock) { dedupBatches.Add(c); System.Threading.Monitor.PulseAll(dedupLock); } })) {
                int dedupSeen;
                lock (dedupLock) { dedupSeen = dedupBatches.Count; }
                string sFirst18 = Path.Combine(kdsStageDir, "ecu1.json");
                File.WriteAllText(sFirst18, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"old18\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sFirst18, DateTime.UtcNow.AddSeconds(-10));
                File.Move(sFirst18, Path.Combine(kdsDedupDir, "ecu1.json"));
                monDedup.ScanNow();
                lock (dedupLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (dedupBatches.Count <= dedupSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(dedupLock, 100); dedupSeen = dedupBatches.Count; }

                string sRetry18 = Path.Combine(kdsStageDir, "ecu1_retry.json");
                File.WriteAllText(sRetry18, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"new18\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sRetry18, DateTime.UtcNow.AddSeconds(2));
                File.Move(sRetry18, Path.Combine(kdsDedupDir, "ecu1_retry.json"));
                monDedup.ScanNow();
                lock (dedupLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (dedupBatches.Count <= dedupSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(dedupLock, 100); dedupSeen = dedupBatches.Count; }

                string sEcu64 = Path.Combine(kdsStageDir, "ecu2.json");
                File.WriteAllText(sEcu64, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":64,\"Token\":\"ok64\"}", new UTF8Encoding(false));
                File.Move(sEcu64, Path.Combine(kdsDedupDir, "ecu2.json"));
                monDedup.ScanNow();
                string finalDedupPayload;
                lock (dedupLock) { DateTime dl = DateTime.UtcNow.AddSeconds(2); while (dedupBatches.Count <= dedupSeen && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(dedupLock, 100); finalDedupPayload = dedupBatches.Count > dedupSeen ? dedupBatches[dedupBatches.Count - 1][0] : ""; }

                Check(finalDedupPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"new18\"}"))) &&
                      !finalDedupPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"old18\"}"))) &&
                      finalDedupPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":64,\"Token\":\"ok64\"}"))),
                    "WatchFolderMonitor deduplicates colliding KdsOffline entryName by newest timestamp without poisoning future ECU drops");
            }

            string kdsSimultaneousDir = Path.Combine(root, "kds-simultaneous");
            Directory.CreateDirectory(kdsSimultaneousDir);
            object simLock = new object();
            System.Collections.Generic.List<string[]> simBatches = new System.Collections.Generic.List<string[]>();
            using (WatchFolderMonitor monSim = new WatchFolderMonitor(kdsSimultaneousDir, kdsReq, false, delegate(string[] c) { lock (simLock) { simBatches.Add(c); System.Threading.Monitor.PulseAll(simLock); } })) {
                string simValidText = "{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Token\":\"simok18\"}";
                string simValidB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(simValidText));
                File.WriteAllText(Path.Combine(kdsStageDir, "00_wrong_vin.json"), "{\"VIN17\":\"WRONGVIN000000000\",\"MessageFormatVersion\":2,\"Token\":\"bad\"}", new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "00_wrong_vin.json"), Path.Combine(kdsSimultaneousDir, "00_wrong_vin.json"));
                File.WriteAllText(Path.Combine(kdsStageDir, "KdsId_0x12_response.json"), simValidText, new UTF8Encoding(false));
                File.Move(Path.Combine(kdsStageDir, "KdsId_0x12_response.json"), Path.Combine(kdsSimultaneousDir, "KdsId_0x12_response.json"));
                monSim.ScanNow();
                bool sawValid = false;
                bool sawMixed = false;
                lock (simLock) {
                    DateTime dl = DateTime.UtcNow.AddSeconds(3);
                    while (DateTime.UtcNow < dl) {
                        for (int bi = 0; bi < simBatches.Count; bi++) {
                            string b = simBatches[bi][0];
                            if (b.Contains("00_wrong_vin.json") && b.Contains(simValidB64)) sawMixed = true;
                            if (b.Contains("KdsId_0x12_response.json") && b.Contains(simValidB64) && !b.Contains("00_wrong_vin.json")) sawValid = true;
                        }
                        if (sawValid) break;
                        System.Threading.Monitor.Wait(simLock, 100);
                    }
                }
                Check(sawValid && !sawMixed, "WatchFolderMonitor co-present invalid JSON does not poison valid KdsId JSON in ignoredStamps");
            }

            string kdsNumDedupDir = Path.Combine(root, "kds-num-dedup");
            Directory.CreateDirectory(kdsNumDedupDir);
            object numLock = new object();
            System.Collections.Generic.List<string[]> numBatches = new System.Collections.Generic.List<string[]>();
            using (WatchFolderMonitor monNum = new WatchFolderMonitor(kdsNumDedupDir, kdsReq, false, delegate(string[] c) { lock (numLock) { numBatches.Add(c); System.Threading.Monitor.PulseAll(numLock); } })) {
                string sA1 = Path.Combine(kdsStageDir, "KdsId_0x12_attempt1.json");
                File.WriteAllText(sA1, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"att1\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sA1, DateTime.UtcNow.AddSeconds(-20));
                File.Move(sA1, Path.Combine(kdsNumDedupDir, "KdsId_0x12_attempt1.json"));

                string sA2 = Path.Combine(kdsStageDir, "KdsId_0x012_attempt2.json");
                File.WriteAllText(sA2, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"att2\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sA2, DateTime.UtcNow.AddSeconds(-5));
                File.Move(sA2, Path.Combine(kdsNumDedupDir, "KdsId_0x012_attempt2.json"));

                string sRetry = Path.Combine(kdsStageDir, "retry.json");
                File.WriteAllText(sRetry, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"new18\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sRetry, DateTime.UtcNow.AddSeconds(2));
                File.Move(sRetry, Path.Combine(kdsNumDedupDir, "retry.json"));

                string sOther = Path.Combine(kdsStageDir, "ecu2.json");
                File.WriteAllText(sOther, "{\"VIN17\":\"TEST0000000000000\",\"KdsId\":64,\"Token\":\"ok64\"}", new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(sOther, DateTime.UtcNow.AddSeconds(3));
                File.Move(sOther, Path.Combine(kdsNumDedupDir, "ecu2.json"));

                monNum.ScanNow();
                string numPayload = "";
                lock (numLock) {
                    DateTime dl = DateTime.UtcNow.AddSeconds(3);
                    while (numBatches.Count == 0 && DateTime.UtcNow < dl) System.Threading.Monitor.Wait(numLock, 100);
                    if (numBatches.Count > 0) numPayload = numBatches[numBatches.Count - 1][0];
                }
                Check(numPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"new18\"}"))) &&
                      numPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":64,\"Token\":\"ok64\"}"))) &&
                      !numPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"att1\"}"))) &&
                      !numPayload.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"VIN17\":\"TEST0000000000000\",\"KdsId\":18,\"Token\":\"att2\"}"))),
                    "WatchFolderMonitor deduplicates KdsOffline replies by parsed numeric KdsId across distinct filenames");
            }

            RunWorkbenchAndBagTests(root);
            RunPhase2CoreRegressionTests(root);

            Console.WriteLine("Passed " + count + " core checks. Synthetic sessions: " + root);
            return 0;
        } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
        finally { WorkbenchStorage.OverrideRootForTest = null; }
    }

    private static void RunWorkbenchAndBagTests(string root)
    {
        Check(WorkbenchStorage.TryEnsureSharedProtectedRoot(), "WorkbenchStorage initializes isolated test root");
        Throws<IOException>(delegate {
            WorkbenchStorage.EnsureChildPathSafe(WorkbenchStorage.VehicleBagsRoot, Path.Combine(root, "outside.txt"));
        }, "WorkbenchStorage rejects path traversal outside root");

        const string vin = "WBA12345678901234";
        WorkbenchRuntimeStatus.RecordAutoFeedForProcess(4242, vin, "SfaToken");
        WorkbenchRuntimeStatus.RecordAutoFeedForProcess(4242, vin, "Sec4Diag");
        WorkbenchProcessStatus st = WorkbenchRuntimeStatus.ReadForProcess(4242);
        Check(st != null && st.Pid == 4242 && st.Vin == vin && st.AutoFeedCount == 2 && st.LastKind == "Sec4Diag",
            "WorkbenchRuntimeStatus tracks per-process VIN and auto-feed count");
        WorkbenchRuntimeStatus.CleanupForProcess(4242);
        Check(WorkbenchRuntimeStatus.ReadForProcess(4242) == null, "WorkbenchRuntimeStatus cleanup deletes process file");

        string bagInputs = Path.Combine(root, "bag-inputs");
        Directory.CreateDirectory(bagInputs);
        string certB64 = Convert.ToBase64String(BuildValidCertDer(DateTime.UtcNow.AddDays(-5), DateTime.UtcNow.AddDays(90)));
        string sec4File = Path.Combine(bagInputs, "sec4.json");
        string sec4Reply = "{\"vin17\":\"" + vin + "\",\"certificate\":\"" + certB64 + "\",\"certificateChain\":[\"" + certB64 + "\"]}";
        File.WriteAllText(sec4File, sec4Reply, new UTF8Encoding(false));
        string sfaFile = Path.Combine(bagInputs, "sfa.json");
        string sfaReply = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        File.WriteAllText(sfaFile, sfaReply, new UTF8Encoding(false));
        string zipFile = Path.Combine(bagInputs, "multi.zip");
        using (ZipArchive za = ZipFile.Open(zipFile, ZipArchiveMode.Create)) {
            ZipArchiveEntry e1 = za.CreateEntry("zip_sfa.json");
            using (StreamWriter sw = new StreamWriter(e1.Open(), new UTF8Encoding(false))) sw.Write(sfaReply);
            ZipArchiveEntry e2 = za.CreateEntry("zip_sec4.json");
            using (StreamWriter sw = new StreamWriter(e2.Open(), new UTF8Encoding(false))) sw.Write(sec4Reply);
        }

        string nestedInnerZip = Path.Combine(bagInputs, "inner_sfa.zip");
        using (ZipArchive innerZa = ZipFile.Open(nestedInnerZip, ZipArchiveMode.Create)) {
            ZipArchiveEntry ie = innerZa.CreateEntry("inner.json");
            using (StreamWriter sw = new StreamWriter(ie.Open(), new UTF8Encoding(false))) sw.Write(sfaReply);
        }
        string nestedOuterZip = Path.Combine(bagInputs, "nested_bundle.zip");
        using (ZipArchive outerZa = ZipFile.Open(nestedOuterZip, ZipArchiveMode.Create)) {
            outerZa.CreateEntryFromFile(nestedInnerZip, "inner_sfa.zip");
        }

        VehicleBagImportResult r1 = VehicleBagStore.ImportFiles(new[] { sec4File, sfaFile, zipFile, nestedOuterZip }, "");
        Check(r1.Ok && r1.Vin == vin && r1.Summary != null && r1.Summary.Items.Count == 4,
            "VehicleBagStore imports JSON and composite ZIP into shared VIN bag");

        string foreignFile = Path.Combine(bagInputs, "foreign.json");
        File.WriteAllText(foreignFile, sec4Reply.Replace(vin, "WBA99999999999999"), new UTF8Encoding(false));
        VehicleBagImportResult rForeign = VehicleBagStore.ImportFiles(new[] { foreignFile }, vin);
        Check(!rForeign.Ok && rForeign.ErrorCode == "ErrPkgVinMismatch",
            "VehicleBagStore rejects mismatched VIN payload");

        byte[] standaloneCert = BuildValidCertDer(DateTime.UtcNow.AddDays(-5), DateTime.UtcNow.AddDays(90));
        string noVinCertFile = Path.Combine(bagInputs, "standalone.cer");
        File.WriteAllBytes(noVinCertFile, standaloneCert);
        VehicleBagImportResult rNoVin = VehicleBagStore.ImportFiles(new[] { noVinCertFile }, "");
        Check(!rNoVin.Ok && rNoVin.ErrorCode == "ErrBagNeedVin",
            "VehicleBagStore requires explicit 17-char VIN when valid payload omits VIN");
        VehicleBagImportResult rExplicitVin = VehicleBagStore.ImportFiles(new[] { noVinCertFile }, vin);
        Check(rExplicitVin.Ok && rExplicitVin.Vin == vin && rExplicitVin.Summary != null && rExplicitVin.Summary.Items.Count == 5,
            "VehicleBagStore accepts valid VIN-less certificate when explicit VIN is supplied");

        Check(VehicleBagStore.ListBags().Count == 1 && VehicleBagStore.ListBagFiles(vin).Length == 5,
            "VehicleBagStore lists stored VIN bags and payload files");

        string reqJson = "{\"vin17\":\"" + vin + "\",\"publicKey\":\"AA==\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"request\":\"auto-feed\"}";
        AuthRequest secReq = AuthRequest.Create("Sec4Diag", reqJson, Encoding.UTF8.GetBytes(reqJson), vin, "req.json");
        CaptureStore autoStore = new CaptureStore(Path.Combine(root, "bag-sessions"));
        int curPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        try {
            CaptureOutcome autoOutcome = EntryPoints.Show(secReq, autoStore,
                delegate(string text) { return new PreparedReply { CertificatePayload = ReplyAdapter.ParseSec4DiagPayload(secReq, text, "CaSubCa") }; },
                System.Threading.CancellationToken.None);
            WorkbenchProcessStatus fedStatus = WorkbenchRuntimeStatus.ReadForProcess(curPid);
            Check(autoOutcome != null && autoOutcome.Action == CaptureAction.Saved &&
                  autoOutcome.Reply != null && autoOutcome.Reply.CertificatePayload != null &&
                  autoStore.ReadReply(secReq, autoOutcome.SessionDirectory) == sec4Reply &&
                  fedStatus != null && fedStatus.Vin == vin && fedStatus.AutoFeedCount >= 1,
                "EntryPoints.Show auto-feeds from VehicleBag without popup and records runtime status");
        }
        finally {
            WorkbenchRuntimeStatus.CleanupForProcess(curPid);
        }

        string kdsFile = Path.Combine(bagInputs, "KdsId_0x12_response.json");
        string kdsReply = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"Token\":\"kdspass\"}";
        File.WriteAllText(kdsFile, kdsReply, new UTF8Encoding(false));
        VehicleBagImportResult rKds = VehicleBagStore.ImportFiles(new[] { kdsFile }, vin);
        Check(rKds.Ok, "VehicleBagStore adds KdsOffline reply alongside Sec4Diag in same VIN bag");

        string kdsReqJson = "{\"vin17\":\"" + vin + "\",\"flow\":\"KdsOffline\"}";
        AuthRequest kdsReq = AuthRequest.Create("KdsOffline", kdsReqJson, Encoding.UTF8.GetBytes(kdsReqJson), vin, "KdsRequest.json");
        try {
            CaptureOutcome kdsAuto = EntryPoints.Show(kdsReq, autoStore,
                delegate(string text) { return new PreparedReply { KdsOfflineZipBytes = ReplyAdapter.ParseKdsOfflineArchive(kdsReq, text) }; },
                System.Threading.CancellationToken.None);
            Check(kdsAuto != null && kdsAuto.Action == CaptureAction.Saved &&
                  kdsAuto.Reply != null && kdsAuto.Reply.KdsOfflineZipBytes != null,
                "KdsOffline auto-feeds from VehicleBag cleanly when non-KDS Sec4Diag JSON shares same bag");
        }
        finally {
            WorkbenchRuntimeStatus.CleanupForProcess(curPid);
        }

        byte[] collideFscZip = CreatePairedCollideFscZip(bagInputs, vin);
        string collideZipPath = Path.Combine(bagInputs, "fsc_collide.zip");
        File.WriteAllBytes(collideZipPath, collideFscZip);
        string collideCertPath = Path.Combine(bagInputs, "fsc_companion.der");
        File.WriteAllBytes(collideCertPath, collidePairCert);
        VehicleBagImportResult rCollide = VehicleBagStore.ImportFiles(new[] { collideZipPath, collideCertPath }, vin);
        Check(rCollide.Ok && rCollide.Summary != null &&
              System.Linq.Enumerable.Any(rCollide.Summary.Items, it => it.FileName == "ecu1_shared.fsc") &&
              System.Linq.Enumerable.Any(rCollide.Summary.Items, it => it.FileName == "ecu2_shared.fsc"),
            "VehicleBagStore composite ZIP disambiguates same-basename entries in distinct subdirectories");

        string dotZipPath = Path.Combine(bagInputs, "dots-substr.zip");
        using (FileStream dfs = File.Create(dotZipPath))
        using (ZipArchive dza = new ZipArchive(dfs, ZipArchiveMode.Create)) {
            ZipArchiveEntry de = dza.CreateEntry("foo..bar/sec4.json");
            using (Stream ds = de.Open()) {
                byte[] b = Encoding.UTF8.GetBytes(sec4Reply);
                ds.Write(b, 0, b.Length);
            }
        }
        VehicleBagImportResult rDots = VehicleBagStore.ImportFiles(new[] { dotZipPath }, vin);
        Check(!rDots.Ok && rDots.ErrorCode == "ErrPkgZipEntryPath",
            "VehicleBagStore rejects ZIP entries containing '..' substring");

        string ncd18ZipPath = Path.Combine(bagInputs, "ncd-18mb.zip");
        byte[] nineMb = new byte[9 * 1024 * 1024];
        using (FileStream nfs = File.Create(ncd18ZipPath))
        using (ZipArchive nza = new ZipArchive(nfs, ZipArchiveMode.Create)) {
            ZipArchiveEntry eFp = nza.CreateEntry("fp.xml");
            using (Stream sFp = eFp.Open()) { byte[] b = Encoding.UTF8.GetBytes("<fa />"); sFp.Write(b, 0, b.Length); }
            ZipArchiveEntry eN1 = nza.CreateEntry("ncd/" + vin + "/CAFD_00000001_001_001_001.ncd");
            using (Stream sN1 = eN1.Open()) sN1.Write(nineMb, 0, nineMb.Length);
            ZipArchiveEntry eN2 = nza.CreateEntry("ncd/" + vin + "/CAFD_00000002_001_001_001.ncd");
            using (Stream sN2 = eN2.Open()) sN2.Write(nineMb, 0, nineMb.Length);
        }
        VehicleBagImportResult rNcd18 = VehicleBagStore.ImportFiles(new[] { ncd18ZipPath }, vin);
        Check(rNcd18.Ok && rNcd18.Vin == vin,
            "VehicleBagStore imports 18 MB precomputed NCD ZIP (<=32 MB limit)");

        string nestedSub = Path.Combine(WorkbenchStorage.VehicleBagsRoot, vin, "nested");
        Directory.CreateDirectory(nestedSub);
        File.WriteAllText(Path.Combine(nestedSub, "dummy.txt"), "x");
        string exportedBagZip = Path.Combine(bagInputs, "exported_bag.zip");
        int exportedCount = VehicleBagStore.ExportBagArchive(vin, exportedBagZip);
        Check(exportedCount >= 4 && File.Exists(exportedBagZip), "VehicleBagStore ExportBagArchive exports bag files to ZIP");
        using (ZipArchive exZa = ZipFile.OpenRead(exportedBagZip)) {
            Check(exZa.Entries.Count == exportedCount && exZa.GetEntry("bag.json") == null,
                "ExportBagArchive excludes bag.json manifest and preserves payload count");
        }

        string bagReplyVin = "WBA76543210987654";
        string bagReplyJson = "{\"VIN17\":\"" + bagReplyVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        string bagReplyJson2 = "{\"VIN17\":\"" + bagReplyVin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001B\",\"DiagnosisAddress\":\"0x40\",\"TokenId\":\"2\",\"TokenRaw\":\"0xCC\",\"SigningCert\":\"0xDD\"}]}";
        Check(VehicleBagStore.TrySaveVerifiedReply(bagReplyVin, "SfaPackage", bagReplyJson) &&
              VehicleBagStore.GetBag(bagReplyVin) != null &&
              VehicleBagStore.ListBagFiles(bagReplyVin).Length == 1,
            "VehicleBagStore TrySaveVerifiedReply persists verified reply into VIN bag");
        Check(VehicleBagStore.TrySaveVerifiedReply(bagReplyVin, "SfaPackage", bagReplyJson2) &&
              VehicleBagStore.TrySaveVerifiedReply(bagReplyVin, "SfaPackage", bagReplyJson2) &&
              VehicleBagStore.ListBagFiles(bagReplyVin).Length == 2,
            "VehicleBagStore TrySaveVerifiedReply preserves distinct targets of same kind without duplicating identical replies");

        string ibacRejectFile = Path.Combine(bagInputs, "ibac_code.txt");
        string sampleIbac = IbacVerifier.GenerateCode("0084", vin, DateTime.Now.Date.AddDays(30), 5);
        File.WriteAllText(ibacRejectFile, "0084:" + sampleIbac, new UTF8Encoding(false));
        VehicleBagImportResult rIbacBagFile = VehicleBagStore.ImportFiles(new[] { ibacRejectFile }, vin);
        Check(!rIbacBagFile.Ok && rIbacBagFile.ErrorCode == "ErrPkgUnknownFormat",
            "VehicleBagStore rejects IBAC code files consistently with Verify Save Bag");
        string ibacPasteTemp = Path.Combine(bagInputs, "ibac_paste.json");
        File.WriteAllText(ibacPasteTemp, sampleIbac, new UTF8Encoding(false));
        VehicleBagImportResult rIbacBagPaste = VehicleBagStore.ImportFiles(new[] { ibacPasteTemp }, vin);
        Check(!rIbacBagPaste.Ok && rIbacBagPaste.ErrorCode == "ErrPkgUnknownFormat",
            "VehicleBagStore rejects pasted IBAC code consistently without polluting VIN bag");

        RequestHistoryStore.ClearAll();
        byte[] histBytes1 = Encoding.UTF8.GetBytes("{\"vin17\":\"" + vin + "\",\"request\":\"first\"}");
        byte[] histBytes2 = Encoding.UTF8.GetBytes("{\"vin17\":\"" + bagReplyVin + "\",\"request\":\"second\"}");
        RequestHistoryStore.Record(vin, "Sec4Diag", "req1.json", "crp_subCA_4ISTA", histBytes1);
        RequestHistoryStore.Record(bagReplyVin, "SfaPackage", "req2.json", "0x12:0x001A", histBytes2);
        RequestHistoryStore.Record(vin, "Sec4Diag", "req1.json", "crp_subCA_4ISTA", histBytes1);
        var histList = RequestHistoryStore.ListRecent();
        Check(histList.Count == 2 && histList[0].Vin == vin && histList[1].Vin == bagReplyVin,
            "RequestHistoryStore deduplicates identical requests and orders newest first");
        string histExportPath = Path.Combine(bagInputs, "reexport_req1.json");
        Check(RequestHistoryStore.ExportEntry(histList[0].Id, histExportPath) &&
              File.ReadAllText(histExportPath) == Encoding.UTF8.GetString(histBytes1) &&
              RequestHistoryStore.ReadPayloadText(histList[0].Id) == Encoding.UTF8.GetString(histBytes1),
            "RequestHistoryStore exports and reads exact original request payload");
        RequestHistoryStore.ClearAll();
        Check(RequestHistoryStore.ListRecent().Count == 0, "RequestHistoryStore ClearAll removes recorded requests");

        Check(VehicleBagStore.ClearBag(vin) && VehicleBagStore.ClearBag(bagReplyVin) &&
              VehicleBagStore.GetBag(vin) == null && VehicleBagStore.ClearAllBags() == 0,
            "VehicleBagStore ClearBag removes nested directories and clears all bags");
    }

    private static void RunPhase2CoreRegressionTests(string root)
    {
        const string vin = "WBAPH200000000001";
        string normWatch;
        string watchErr;
        Check(!WorkbenchStorage.TryValidateWatchDirectory("", out normWatch, out watchErr) && watchErr == "ErrWatchDirRequired",
            "TryValidateWatchDirectory rejects empty candidate with ErrWatchDirRequired");
        Check(!WorkbenchStorage.TryValidateWatchDirectory("relative\\watch", out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects relative path");
        Check(!WorkbenchStorage.TryValidateWatchDirectory("C:drive_rel", out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects drive-relative path");
        Check(!WorkbenchStorage.TryValidateWatchDirectory("\\\\server\\share\\watch", out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects UNC network path");
        Check(!WorkbenchStorage.TryValidateWatchDirectory("C:\\", out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects drive root");
        Check(!WorkbenchStorage.TryValidateWatchDirectory(Environment.GetFolderPath(Environment.SpecialFolder.Windows), out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects Windows system directory");
        Check(!WorkbenchStorage.TryValidateWatchDirectory(WorkbenchStorage.WorkbenchRoot, out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects WorkbenchRoot");

        string fakeIstaRoot = Path.Combine(root, "fake-ista");
        string fakeIstaBin = Path.Combine(fakeIstaRoot, "TesterGUI", "bin", "Release");
        Directory.CreateDirectory(fakeIstaBin);
        File.WriteAllText(Path.Combine(fakeIstaBin, "ISTAGUI.exe"), "stub");
        Check(!WorkbenchStorage.TryValidateWatchDirectory(fakeIstaRoot, out normWatch, out watchErr) && watchErr == "ErrWatchDirIsta" &&
              !WorkbenchStorage.TryValidateWatchDirectory(Path.Combine(fakeIstaRoot, "SubWatch"), out normWatch, out watchErr) && watchErr == "ErrWatchDirIsta" &&
              !WorkbenchStorage.TryValidateWatchDirectory(Path.Combine(fakeIstaBin, "ISTAGUI.exe"), out normWatch, out watchErr) && watchErr == "ErrWatchDirInvalid",
            "TryValidateWatchDirectory rejects ISTA installation root and subdirectories with ErrWatchDirIsta and existing files with ErrWatchDirInvalid");

        string juncWatch = Path.Combine(root, "junc-link");
        Check(!WorkbenchStorage.TryValidateWatchDirectory(juncWatch, out normWatch, out watchErr) && watchErr == "ErrWatchDirReparse",
            "TryValidateWatchDirectory rejects directory junction with ErrWatchDirReparse");

        string validWatchDir = Path.Combine(root, "valid-watch-dir");
        Directory.CreateDirectory(validWatchDir);
        Check(WorkbenchStorage.TryValidateWatchDirectory(validWatchDir + "\\", out normWatch, out watchErr) &&
              normWatch == validWatchDir && watchErr == null,
            "TryValidateWatchDirectory normalizes valid local directory");

        int livePid = System.Diagnostics.Process.GetCurrentProcess().Id;
        int deadPid = 99999991;
        WorkbenchRuntimeStatus.RecordAutoFeedForProcess(livePid, vin, "Sec4Diag");
        WorkbenchRuntimeStatus.RecordAutoFeedForProcess(deadPid, vin, "SfaToken");
        Check(WorkbenchRuntimeStatus.ReadForProcess(livePid) != null && WorkbenchRuntimeStatus.ReadForProcess(deadPid) != null,
            "Runtime status files exist before SweepStaleRuntimeStatuses");
        WorkbenchStorage.SweepStaleRuntimeStatuses();
        Check(WorkbenchRuntimeStatus.ReadForProcess(livePid) != null && WorkbenchRuntimeStatus.ReadForProcess(deadPid) == null,
            "WorkbenchStorage.SweepStaleRuntimeStatuses deletes dead-PID status while keeping live-PID status");
        WorkbenchRuntimeStatus.CleanupForProcess(livePid);

        string userWatchDir = Path.Combine(root, "user-watch-dir");
        Directory.CreateDirectory(userWatchDir);
        try {
            WorkbenchStorage.ForceAdminForTest = true;
            UserSettings adminInitial = new UserSettings {
                Language = "zh-CN",
                WatchEnabled = false,
                WatchDirectory = validWatchDir,
                AutoExportToWatch = false,
                TimeoutSeconds = 600,
                LastIstaPath = fakeIstaRoot
            };
            adminInitial.Save();
            Check(File.Exists(WorkbenchStorage.SettingsPath), "Admin UserSettings.Save writes shared SettingsPath");

            WorkbenchStorage.ForceAdminForTest = false;
            UserSettings nonAdminEdit = UserSettings.Load();
            Check(nonAdminEdit.Language == "zh-CN" && nonAdminEdit.LastIstaPath == fakeIstaRoot,
                "Non-admin UserSettings.Load reads baseline shared SettingsPath");
            nonAdminEdit.Language = "ja-JP";
            nonAdminEdit.WatchEnabled = true;
            nonAdminEdit.WatchDirectory = userWatchDir;
            nonAdminEdit.AutoExportToWatch = true;
            nonAdminEdit.TimeoutSeconds = 300;
            nonAdminEdit.LastIstaPath = "C:\\ShouldNotOverwriteAdminIstaPath";
            nonAdminEdit.Save();
            Check(File.Exists(WorkbenchStorage.UserSettingsPath),
                "Non-admin UserSettings.Save persists to UserSettingsPath without elevation");

            UserSettings nonAdminReloaded = UserSettings.Load();
            Check(nonAdminReloaded.Language == "ja-JP" &&
                  nonAdminReloaded.WatchEnabled &&
                  nonAdminReloaded.WatchDirectory == userWatchDir &&
                  nonAdminReloaded.AutoExportToWatch &&
                  nonAdminReloaded.TimeoutSeconds == 300 &&
                  nonAdminReloaded.LastIstaPath == fakeIstaRoot,
                "Non-admin UserSettings.Load overlays newer UserSettingsPath while preserving shared LastIstaPath");

            JObject injectedOverlay = JObject.Parse(File.ReadAllText(WorkbenchStorage.UserSettingsPath, Encoding.UTF8));
            injectedOverlay["lastIstaPath"] = "C:\\InjectedIstaPath";
            File.WriteAllText(WorkbenchStorage.UserSettingsPath, injectedOverlay.ToString(), new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(WorkbenchStorage.UserSettingsPath, DateTime.UtcNow.AddMinutes(1));

            WorkbenchStorage.ForceAdminForTest = true;
            WorkbenchStorage.EnforceAclsInTest = true;
            try {
                UserSettings aclIsolated = UserSettings.Load();
                Check(aclIsolated.Language == "zh-CN" && !aclIsolated.WatchEnabled && aclIsolated.LastIstaPath == fakeIstaRoot,
                    "UserSettings.Load skips UserSettingsPath when EnforceAclsInTest is active");
            }
            finally {
                WorkbenchStorage.EnforceAclsInTest = false;
            }

            UserSettings adminCheck = UserSettings.Load();
            Check(adminCheck.LastIstaPath == fakeIstaRoot &&
                  adminCheck.Language == "ja-JP" &&
                  adminCheck.WatchEnabled &&
                  adminCheck.WatchDirectory == userWatchDir &&
                  adminCheck.AutoExportToWatch &&
                  adminCheck.TimeoutSeconds == 300,
                "Admin UserSettings.Load syncs validated user watch/language settings while protecting High-Integrity LastIstaPath");
            adminCheck.Language = "en-US";
            adminCheck.TimeoutSeconds = 900;
            adminCheck.Save();
            Check(!File.Exists(WorkbenchStorage.UserSettingsPath),
                "Admin UserSettings.Save cleans stale UserSettingsPath for current user");

            WorkbenchStorage.ForceAdminForTest = false;
            UserSettings afterAdminSync = UserSettings.Load();
            Check(afterAdminSync.Language == "en-US" &&
                  afterAdminSync.TimeoutSeconds == 900 &&
                  afterAdminSync.WatchEnabled &&
                  afterAdminSync.WatchDirectory == userWatchDir &&
                  afterAdminSync.AutoExportToWatch &&
                  afterAdminSync.LastIstaPath == fakeIstaRoot,
                "Admin Save preserves synced user WatchDirectory and syncs cleanly back to non-admin");

            File.WriteAllText(WorkbenchStorage.UserSettingsPath,
                "{\"language\":\"zh-CN\",\"watchEnabled\":true,\"watchDirectory\":\"C:\\\\Windows\\\\System32\",\"timeoutSeconds\":180,\"lastIstaPath\":\"C:\\\\Evil\"}",
                new UTF8Encoding(false));
            File.SetLastWriteTimeUtc(WorkbenchStorage.UserSettingsPath, DateTime.UtcNow.AddMinutes(5));
            UserSettings sanitizedUser = UserSettings.Load();
            Check(!sanitizedUser.WatchEnabled && sanitizedUser.WatchDirectory == String.Empty && sanitizedUser.TimeoutSeconds == 180 && sanitizedUser.LastIstaPath == fakeIstaRoot,
                "UserSettings.Load rejects disallowed WatchDirectory and ignores lastIstaPath in UserSettingsPath");
        }
        finally {
            WorkbenchStorage.ForceAdminForTest = null;
        }

        VehicleBagFeeder.ResetSessionHistory();
        string retryReqJson = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
        string retryRep1 = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}";
        string retryRep2 = "{\"VIN17\":\"" + vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"2\",\"TokenRaw\":\"0xCC\",\"SigningCert\":\"0xDD\"}]}";
        Check(VehicleBagStore.TrySaveVerifiedReply(vin, "SecureToken", retryRep1), "Seed VIN bag with initial SecureToken reply");
        AuthRequest tokReq1 = AuthRequest.Create("SecureToken", retryReqJson, Encoding.UTF8.GetBytes(retryReqJson), vin, "tok1.json");
        string matchedRaw;
        PreparedReply matchedPrepared;
        bool fed1 = VehicleBagFeeder.TryAutoFeed(tokReq1,
            delegate(string t) { return new PreparedReply { TokenBytes = ReplyAdapter.ParseToken(tokReq1, t) }; },
            out matchedRaw, out matchedPrepared);
        Check(fed1 && matchedRaw == retryRep1, "VehicleBagFeeder auto-feeds matching token on first session request");

        AuthRequest tokReqRetry = AuthRequest.Create("SecureToken", retryReqJson, Encoding.UTF8.GetBytes(retryReqJson), vin, "tok1_retry.json");
        bool fedRetrySame = VehicleBagFeeder.TryAutoFeed(tokReqRetry,
            delegate(string t) { return new PreparedReply { TokenBytes = ReplyAdapter.ParseToken(tokReqRetry, t) }; },
            out matchedRaw, out matchedPrepared);
        Check(!fedRetrySame, "VehicleBagFeeder skips already-fed stale candidate on immediate retry so AuthWindow can open");

        System.Threading.Thread.Sleep(20);
        Check(VehicleBagStore.TrySaveVerifiedReply(vin, "SecureToken", retryRep2), "Save refreshed SecureToken reply into VIN bag");
        bool fedUpdated = VehicleBagFeeder.TryAutoFeed(tokReqRetry,
            delegate(string t) { return new PreparedReply { TokenBytes = ReplyAdapter.ParseToken(tokReqRetry, t) }; },
            out matchedRaw, out matchedPrepared);
        Check(fedUpdated && matchedRaw == retryRep2, "VehicleBagFeeder auto-feeds newly saved replacement reply on retry");
        VehicleBagStore.ClearBag(vin);
        VehicleBagFeeder.ResetSessionHistory();

        const string dualVin = "WBADUAL0000000001";
        byte[] expiredDer = BuildValidCertDer(DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(-2));
        byte[] freshDer = BuildValidCertDer(DateTime.UtcNow.AddDays(-2), DateTime.UtcNow.AddDays(90));
        string dualInputs = Path.Combine(root, "dual-bag-inputs");
        Directory.CreateDirectory(dualInputs);
        string freshFile = Path.Combine(dualInputs, "shared_cert.cer");
        File.WriteAllBytes(freshFile, freshDer);
        try {
            WorkbenchStorage.ForceAdminForTest = false;
            string userBagDir = Path.Combine(WorkbenchStorage.UserVehicleBagsRoot, dualVin);
            Directory.CreateDirectory(userBagDir);
            string staleUserCertPath = Path.Combine(userBagDir, "shared_cert.cer");
            File.WriteAllBytes(staleUserCertPath, expiredDer);
            File.SetLastWriteTimeUtc(staleUserCertPath, DateTime.UtcNow.AddHours(-2));
            string staleManifest = "{\"schemaVersion\":1,\"vin\":\"" + dualVin + "\",\"updatedUtc\":\"" + DateTime.UtcNow.AddHours(-2).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\",\"items\":[{\"fileName\":\"shared_cert.cer\",\"kind\":\"X509Certificate\",\"itemCount\":1,\"certValidity\":\"Expired\",\"notAfterUtc\":\"" + DateTime.UtcNow.AddDays(-2).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\"}]}";
            File.WriteAllText(Path.Combine(userBagDir, "bag.json"), staleManifest, new UTF8Encoding(false));

            string sharedBagDir = Path.Combine(WorkbenchStorage.VehicleBagsRoot, dualVin);
            Directory.CreateDirectory(sharedBagDir);
            string newerSharedCertPath = Path.Combine(sharedBagDir, "shared_cert.cer");
            File.WriteAllBytes(newerSharedCertPath, freshDer);
            File.SetLastWriteTimeUtc(newerSharedCertPath, DateTime.UtcNow);
            string newerManifest = "{\"schemaVersion\":1,\"vin\":\"" + dualVin + "\",\"updatedUtc\":\"" + DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\",\"items\":[{\"fileName\":\"shared_cert.cer\",\"kind\":\"X509Certificate\",\"itemCount\":1,\"certValidity\":\"Valid\",\"notAfterUtc\":\"" + DateTime.UtcNow.AddDays(90).ToString("o", System.Globalization.CultureInfo.InvariantCulture) + "\"}]}";
            File.WriteAllText(Path.Combine(sharedBagDir, "bag.json"), newerManifest, new UTF8Encoding(false));

            VehicleBagSummary mergedBag = VehicleBagStore.GetBag(dualVin);
            Check(mergedBag != null && mergedBag.Items.Count == 1 && mergedBag.Items[0].CertValidity == CertValidityState.Valid && !mergedBag.HasExpiredCert,
                "VehicleBagStore.GetBag prefers newer VehicleBagsRoot item over older UserVehicleBagsRoot item");

            WorkbenchStorage.ForceAdminForTest = true;
            VehicleBagImportResult adminOverwrite = VehicleBagStore.ImportFiles(new[] { freshFile }, dualVin);
            Check(adminOverwrite.Ok && !File.Exists(staleUserCertPath),
                "Admin VehicleBagStore.ImportFiles cleans shadowed same-name file in UserVehicleBagsRoot");
        }
        finally {
            WorkbenchStorage.ForceAdminForTest = null;
            VehicleBagStore.ClearBag(dualVin);
        }

        string exportFailWatch = Path.Combine(root, "watch-export-fail");
        Directory.CreateDirectory(exportFailWatch);
        string exportTarget = Path.Combine(exportFailWatch, "locked_name.json");
        string expReqPayload = "{\"VIN17\":\"" + vin + "\",\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"0x1\"}]}]}";
        AuthRequest expReq = AuthRequest.Create("SecureToken", expReqPayload, Encoding.UTF8.GetBytes(expReqPayload), vin, "locked_name.json");
        int deliveredAfterFailedExport = 0;
        using (FileStream holdLock = new FileStream(exportTarget, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {
            using (WatchFolderMonitor monFail = new WatchFolderMonitor(exportFailWatch, expReq, true, delegate { deliveredAfterFailedExport++; })) {
                Check(!monFail.AutoExportSucceeded && !String.IsNullOrEmpty(monFail.LastExportError),
                    "WatchFolderMonitor records AutoExportSucceeded=false when ExportRequest fails");
                holdLock.Close();
                File.WriteAllText(exportTarget, retryRep1, new UTF8Encoding(false));
                File.SetLastWriteTimeUtc(exportTarget, DateTime.UtcNow.AddSeconds(5));
                monFail.ScanNow();
                DateTime waitLimit = DateTime.UtcNow.AddSeconds(2);
                while (deliveredAfterFailedExport == 0 && DateTime.UtcNow < waitLimit) {
                    System.Threading.Thread.Sleep(50);
                }
                Check(deliveredAfterFailedExport > 0,
                    "Failed auto-export does not poison target filename in exportedFiles");
            }
        }

        string isolatedCapRoot = Path.Combine(root, "cap-override-sessions");
        CaptureStore.OverrideRootForTest = isolatedCapRoot;
        try {
            Check(CaptureStore.DefaultRoot == Path.GetFullPath(isolatedCapRoot),
                "CaptureStore.OverrideRootForTest redirects DefaultRoot");
            CaptureStore pruneStore = new CaptureStore(isolatedCapRoot);
            string keepDir = Path.Combine(isolatedCapRoot, "unrelated-folder");
            Directory.CreateDirectory(keepDir);
            File.WriteAllText(Path.Combine(keepDir, "keep.txt"), "safe");

            List<string> savedDirs = new List<string>();
            for (int i = 0; i < 6; i++) {
                AuthRequest r = AuthRequest.Create("SecureToken", expReqPayload, Encoding.UTF8.GetBytes(expReqPayload), vin, "p" + i + ".json");
                savedDirs.Add(pruneStore.Save(r, retryRep1));
            }
            string oldMetaPath = Path.Combine(savedDirs[0], "session.json");
            string oldMetaText = File.ReadAllText(oldMetaPath, Encoding.UTF8);
            JObject oldMetaObj = JObject.Parse(oldMetaText);
            oldMetaObj["createdAtUtc"] = DateTime.UtcNow.AddHours(-30).ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            File.WriteAllText(oldMetaPath, oldMetaObj.ToString(), new UTF8Encoding(false));

            pruneStore.PruneStaleSessions(TimeSpan.FromHours(24), 3);
            int remainingSessions = 0;
            for (int i = 0; i < savedDirs.Count; i++) {
                if (Directory.Exists(savedDirs[i])) remainingSessions++;
            }
            Check(!Directory.Exists(savedDirs[0]) && remainingSessions <= 3 && File.Exists(Path.Combine(keepDir, "keep.txt")),
                "CaptureStore.PruneStaleSessions removes >24h and excess sessions while preserving unrelated directories");

            string voBagRoot = Path.Combine(root, "vo-rescue-bag-root");
            string prevWb = WorkbenchStorage.OverrideRootForTest;
            bool prevEnf = WorkbenchStorage.EnforceAclsInTest;
            try {
                WorkbenchStorage.OverrideRootForTest = voBagRoot;
                WorkbenchStorage.EnforceAclsInTest = false;
                string voXml = "<?xml version=\"1.0\" encoding=\"utf-8\"?><vehicleOrders><order><coding vinLong=\"" + vin + "\" checkDigit=\"0\" location=\"DE\" time=\"2026-06-01T00:00:00Z\"><checksum>0</checksum><model type=\"5U91\" buildVersion=\"0720\">G20</model><paintCode>0475</paintCode><upholstery>KHSW</upholstery><options><option>1CB</option><option>2TB</option></options></coding></order></vehicleOrders>";
                string esysNoVin = "<?xml version=\"1.0\" encoding=\"utf-8\"?><faList><fa><standardFA entwicklungsbaureihe=\"G20\" faVersion=\"3\" lackcode=\"0475\" polstercode=\"KHSW\" typschluessel=\"5U91\" zeitkriterium=\"0720\"><salapa>1CB 2TB</salapa></standardFA></fa></faList>";
                BlankRescueProfile prof = new BlankRescueProfile { Vin17 = vin, Series = "G20", TypeKey = "5U91", BuildILevel = "S18A-20-07-500", FaXml = voXml };
                prof.EcuAddresses.Add(0x10);
                string fVo = Path.Combine(root, "core_vo.xml");
                string fEsys = Path.Combine(root, "core_esys.xml");
                string fRescue = Path.Combine(root, "core_rescue.json");
                File.WriteAllText(fVo, voXml, new UTF8Encoding(false));
                File.WriteAllText(fEsys, esysNoVin, new UTF8Encoding(false));
                File.WriteAllText(fRescue, prof.ToJson(), new UTF8Encoding(false));

                VehicleBagImportResult vr = VehicleBagStore.ImportFiles(new[] { fVo, fEsys, fRescue }, vin, DateTime.UtcNow);
                bool hasBagVo = false;
                bool hasBagRescue = false;
                if (vr.Summary != null && vr.Summary.Items != null) {
                    for (int bi = 0; bi < vr.Summary.Items.Count; bi++) {
                        if (vr.Summary.Items[bi].Kind == InspectedPackageKind.VehicleOrderXml) hasBagVo = true;
                        if (vr.Summary.Items[bi].Kind == InspectedPackageKind.BlankGatewayRescue) hasBagRescue = true;
                    }
                }
                Check(vr.Ok && vr.AddedCount == 3 && hasBagVo && hasBagRescue,
                    "VehicleBagStore imports VehicleOrderXml and BlankGatewayRescue into per-VIN bag");

                VehicleBagFeeder.ResetSessionHistory();
                AuthRequest voReq = AuthRequest.FromVehicleOrder("{\"vin17\":\"" + vin + "\",\"flow\":\"VehicleOrder\"}", vin);
                string matchedVoRaw;
                PreparedReply matchedVoRep;
                bool voFed = VehicleBagFeeder.TryAutoFeed(voReq, delegate(string txt) {
                    BlankRescueProfile paired;
                    OfflineVehicleOrderData parsedVo = ReplyAdapter.ParseVehicleOrder(voReq, txt, out paired);
                    return new PreparedReply { VehicleOrderData = parsedVo, BlankRescueData = paired };
                }, out matchedVoRaw, out matchedVoRep);
                Check(voFed && matchedVoRep != null && matchedVoRep.VehicleOrderData != null && matchedVoRep.VehicleOrderData.TypeKey == "5U91",
                    "VehicleBagFeeder auto-feeds VehicleOrder from per-VIN bag");

                AuthRequest rescueReq = AuthRequest.FromBlankRescue("{\"vin17\":\"" + vin + "\",\"flow\":\"BlankGatewayRescue\"}", vin);
                string matchedResRaw;
                PreparedReply matchedResRep;
                bool resFed = VehicleBagFeeder.TryAutoFeed(rescueReq, delegate(string txt) {
                    return new PreparedReply { BlankRescueData = ReplyAdapter.ParseBlankRescue(rescueReq, txt) };
                }, out matchedResRaw, out matchedResRep);
                Check(resFed && matchedResRep != null && matchedResRep.BlankRescueData != null && matchedResRep.BlankRescueData.BuildILevel == "S18A-20-07-500",
                    "VehicleBagFeeder auto-feeds BlankGatewayRescue from per-VIN bag");

                string[] uncBack = EntryPoints.ListSafeDirectoryFiles(@"\\127.0.0.1\invalid_share\watch");
                string[] uncFwd = EntryPoints.ListSafeDirectoryFiles("//127.0.0.1/invalid_share/watch");
                Check(uncBack.Length == 0 && uncFwd.Length == 0,
                    "EntryPoints.ListSafeDirectoryFiles rejects UNC network paths");

                string voWatchDir = Path.Combine(root, "vo-watch-live");
                Directory.CreateDirectory(voWatchDir);
                List<string[]> deliveredVo = new List<string[]>();
                using (WatchFolderMonitor voMon = new WatchFolderMonitor(voWatchDir, voReq, false, delegate(string[] cands) { deliveredVo.Add(cands); })) {
                    string latin1VoStr = voXml.Replace("encoding=\"utf-8\"", "encoding=\"iso-8859-1\"").Replace("location=\"DE\"", "location=\"M\u00fcnchen\"");
                    byte[] latin1Bytes = Encoding.GetEncoding(28591).GetBytes(latin1VoStr);
                    File.WriteAllBytes(Path.Combine(voWatchDir, "vo_drop.xml"), latin1Bytes);
                    voMon.ScanNow();
                }
                BlankRescueProfile unusedRescue;
                bool voWatchOk = deliveredVo.Count == 1 && deliveredVo[0].Length == 1 &&
                    ReplyAdapter.ParseVehicleOrder(voReq, deliveredVo[0][0], out unusedRescue).TypeKey == "5U91";
                Check(voWatchOk, "WatchFolderMonitor accepts and decodes ISO-8859-1 .xml files for VehicleOrder");

                UiLanguage savedLang = Strings.CurrentLanguage;
                try {
                    Strings.CurrentLanguage = UiLanguage.ZhCn;
                    bool fZh = Strings.Get("FilterVoReply").IndexOf("*.xml", StringComparison.OrdinalIgnoreCase) >= 0;
                    Strings.CurrentLanguage = UiLanguage.EnUs;
                    bool fEn = Strings.Get("FilterVoReply").IndexOf("*.xml", StringComparison.OrdinalIgnoreCase) >= 0;
                    Strings.CurrentLanguage = UiLanguage.JaJp;
                    bool fJa = Strings.Get("FilterVoReply").IndexOf("*.xml", StringComparison.OrdinalIgnoreCase) >= 0;
                    Check(fZh && fEn && fJa, "Localization FilterVoReply includes *.xml across ZH/EN/JA");
                }
                finally {
                    Strings.CurrentLanguage = savedLang;
                }

                Check(EntryPoints.NormalizeAssignedVehicleVin("") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("00000000000000000") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("XXXXXXXXXXXXXXXXX") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("UUUUUUUUUUUUUUUUU") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("YYYYYYYYYYYYYYYYY") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("WBA1234567890123I") == "" &&
                    EntryPoints.NormalizeAssignedVehicleVin("wba5u91000f123456") == "WBA5U91000F123456",
                    "EntryPoints.NormalizeAssignedVehicleVin filters blank, repeating placeholder, and non-ISO-3779 VINs");

                string blankRescueVin = "WBS31AY010FN98765";
                BlankRescueProfile blankProf = new BlankRescueProfile {
                    Vin17 = blankRescueVin,
                    Series = "G80",
                    TypeKey = "31AY",
                    BuildILevel = "S18A-24-07-530"
                };
                blankProf.EcuAddresses.Add(0x10);
                string blankRescueJson = blankProf.ToJson();
                CaptureStore blankStore = new CaptureStore(Path.Combine(root, "blank-rescue-sessions"));
                foreach (string rawBlankVin in new[] { "", "XXXXXXXXXXXXXXXXX" }) {
                    VehicleBagStore.ClearBag(blankRescueVin);
                    SyntheticBlankVehicle blankVeh = new SyntheticBlankVehicle { VIN17 = rawBlankVin };
                    string seenReqVin = "UNSET";
                    object dtoObj = EntryPoints.ExecuteZgwRescueDto(blankVeh, typeof(SyntheticRescueDto), null, blankStore,
                        delegate(AuthRequest req, CaptureStore st, Func<string, PreparedReply> prepare) {
                            seenReqVin = req.Vin;
                            PreparedReply rep = prepare(blankRescueJson);
                            string sDir = st.Save(req, blankRescueJson, delegate { });
                            return new CaptureOutcome { Action = CaptureAction.Saved, SessionDirectory = sDir, Reply = rep };
                        });
                    SyntheticRescueDto dto = dtoObj as SyntheticRescueDto;
                    IList<VehicleBagSummary> listedBags = VehicleBagStore.ListBags();
                    bool savedInBag = false;
                    for (int bi = 0; bi < listedBags.Count; bi++) {
                        if (String.Equals(listedBags[bi].Vin, blankRescueVin, StringComparison.OrdinalIgnoreCase)) {
                            savedInBag = true;
                            break;
                        }
                    }
                    Check(seenReqVin == "" && dto != null && dto.Vin == blankRescueVin && savedInBag,
                        "ExecuteZgwRescueDto handles blank/placeholder vehicle VIN '" + rawBlankVin + "', hydrates captured VIN, and persists bag");
                }

                SyntheticBlankVehicle switchedVeh = new SyntheticBlankVehicle { VIN17 = "XXXXXXXXXXXXXXXXX" };
                object rejectedSwitched = EntryPoints.ExecuteZgwRescueDto(switchedVeh, typeof(SyntheticRescueDto), null, blankStore,
                    delegate(AuthRequest req, CaptureStore st, Func<string, PreparedReply> prepare) {
                        switchedVeh.VIN17 = "WBA99999999999999";
                        PreparedReply rep = prepare(blankRescueJson);
                        string sDir = st.Save(req, blankRescueJson, delegate { });
                        return new CaptureOutcome { Action = CaptureAction.Saved, SessionDirectory = sDir, Reply = rep };
                    });
                Check(rejectedSwitched == null,
                    "ExecuteZgwRescueDto rejects blank-VIN capture if vehicle switches to a conflicting real VIN mid-flight");
            }
            finally {
                WorkbenchStorage.OverrideRootForTest = prevWb;
                WorkbenchStorage.EnforceAclsInTest = prevEnf;
            }
        }
        finally {
            CaptureStore.OverrideRootForTest = null;
        }
    }

    private sealed class SyntheticBlankVehicle
    {
        public string VIN17 { get; set; }
    }

    private sealed class SyntheticRescueDto
    {
        public string Vin { get; set; }
    }

    private static byte[] collidePairCert;

    private static byte[] CreatePairedCollideFscZip(string dir, string vin)
    {
        using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(1024)) {
            RSAParameters p = rsa.ExportParameters(false);
            byte[] mod = TrimCertInt(p.Modulus);
            byte[] exp = TrimCertInt(p.Exponent);
            byte[] spki = DerSeq(DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), new byte[] { 0x05, 0x00 }),
                DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, DerSeq(DerTag(0x02, mod), DerTag(0x02, exp)))));
            byte[] alg = DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), new byte[] { 0x05, 0x00 });
            byte[] name = DerSeq(DerTag(0x31, DerSeq(DerTag(0x06, new byte[] { 0x55, 0x04, 0x03 }), DerTag(0x0C, Encoding.UTF8.GetBytes("FscPairCert")))));
            DateTime nb = DateTime.UtcNow.AddDays(-5);
            DateTime na = DateTime.UtcNow.AddDays(90);
            byte[] val = DerSeq(
                DerTag(0x17, Encoding.ASCII.GetBytes(nb.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")),
                DerTag(0x17, Encoding.ASCII.GetBytes(na.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")));
            byte[] tbs = DerSeq(DerTag(0x02, new byte[] { 0x01 }), alg, name, val, name, spki);
            byte[] cSig = rsa.SignData(tbs, CryptoConfig.MapNameToOID("MD5"));
            collidePairCert = DerSeq(tbs, alg, DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, cSig)));

            byte[] fsc1 = BuildBinaryFsc(0x009C, 0x0001, vin, rsa);
            byte[] fsc2 = BuildBinaryFsc(0x00A0, 0x0001, vin, rsa);
            using (MemoryStream ms = new MemoryStream()) {
                using (ZipArchive za = new ZipArchive(ms, ZipArchiveMode.Create, true)) {
                    ZipArchiveEntry e1 = za.CreateEntry("ecu1/shared.fsc");
                    using (Stream s1 = e1.Open()) s1.Write(fsc1, 0, fsc1.Length);
                    ZipArchiveEntry e2 = za.CreateEntry("ecu2/shared.fsc");
                    using (Stream s2 = e2.Open()) s2.Write(fsc2, 0, fsc2.Length);
                }
                return ms.ToArray();
            }
        }
    }

    private static byte[] BuildBinaryFsc(int appNo, int upgIdx, string vin, RSACryptoServiceProvider rsa)
    {
        System.Collections.Generic.List<byte> body = new System.Collections.Generic.List<byte>();
        body.Add(0x01); body.Add(0x04);
        body.Add((byte)((appNo >> 8) & 0xFF)); body.Add((byte)(appNo & 0xFF));
        body.Add((byte)((upgIdx >> 8) & 0xFF)); body.Add((byte)(upgIdx & 0xFF));
        for (int i = 0; i < 8; i++) body.Add((byte)(0x30 + i));
        body.Add(0x00);
        for (int i = 0; i < 8; i++) body.Add((byte)(0x41 + i));
        for (int i = 0; i < 4; i++) body.Add(0x01);
        body.Add(2); body.AddRange(Encoding.ASCII.GetBytes(vin));
        body.AddRange(new byte[] { 0x01, 0x04, 0x20, 0x26, 0x01, 0x01, 0x00, 0x00 });
        for (int i = 0; i < 8; i++) body.Add((byte)(0x50 + i));
        body.AddRange(Encoding.ASCII.GetBytes("202601011200Z "));
        body.Add(0x00);
        byte[] unsignedData = body.ToArray();
        byte[] sig = rsa.SignData(unsignedData, CryptoConfig.MapNameToOID("MD5"));
        byte[] full = new byte[unsignedData.Length + sig.Length];
        Buffer.BlockCopy(unsignedData, 0, full, 0, unsignedData.Length);
        Buffer.BlockCopy(sig, 0, full, unsignedData.Length, sig.Length);
        return full;
    }

    private static byte[] BuildValidCertDer(DateTime notBeforeUtc, DateTime notAfterUtc)
    {
        using (RSACryptoServiceProvider rsa = new RSACryptoServiceProvider(1024)) {
            RSAParameters p = rsa.ExportParameters(false);
            byte[] mod = TrimCertInt(p.Modulus);
            byte[] exp = TrimCertInt(p.Exponent);
            byte[] spki = DerSeq(DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x01 }), new byte[] { 0x05, 0x00 }),
                DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, DerSeq(DerTag(0x02, mod), DerTag(0x02, exp)))));
            byte[] alg = DerSeq(DerTag(0x06, new byte[] { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x01, 0x04 }), new byte[] { 0x05, 0x00 });
            byte[] name = DerSeq(DerTag(0x31, DerSeq(DerTag(0x06, new byte[] { 0x55, 0x04, 0x03 }), DerTag(0x0C, Encoding.UTF8.GetBytes("TestCert")))));
            byte[] val = DerSeq(
                DerTag(0x17, Encoding.ASCII.GetBytes(notBeforeUtc.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")),
                DerTag(0x17, Encoding.ASCII.GetBytes(notAfterUtc.ToString("yyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture) + "Z")));
            byte[] tbs = DerSeq(DerTag(0x02, new byte[] { 0x01 }), alg, name, val, name, spki);
            byte[] sig = rsa.SignData(tbs, CryptoConfig.MapNameToOID("MD5"));
            return DerSeq(tbs, alg, DerTag(0x03, ConcatBytes(new byte[] { 0x00 }, sig)));
        }
    }

    private static byte[] TrimCertInt(byte[] raw)
    {
        int start = 0; while (start < raw.Length - 1 && raw[start] == 0) start++;
        bool needZero = (raw[start] & 0x80) != 0;
        byte[] outB = new byte[(raw.Length - start) + (needZero ? 1 : 0)];
        Buffer.BlockCopy(raw, start, outB, needZero ? 1 : 0, raw.Length - start);
        return outB;
    }

    private static byte[] DerSeq(params byte[][] items) { return DerTag(0x30, ConcatBytes(items)); }

    private static byte[] DerTag(byte tag, byte[] content)
    {
        System.Collections.Generic.List<byte> len = new System.Collections.Generic.List<byte>(); int n = content.Length;
        if (n < 128) len.Add((byte)n);
        else { System.Collections.Generic.List<byte> t = new System.Collections.Generic.List<byte>(); while (n > 0) { t.Insert(0, (byte)(n & 0xFF)); n >>= 8; } len.Add((byte)(0x80 | t.Count)); len.AddRange(t); }
        byte[] r = new byte[1 + len.Count + content.Length]; r[0] = tag; len.CopyTo(r, 1);
        Buffer.BlockCopy(content, 0, r, 1 + len.Count, content.Length); return r;
    }

    private static byte[] ConcatBytes(params byte[][] parts)
    {
        int total = 0; foreach (byte[] pt in parts) total += pt.Length;
        byte[] res = new byte[total]; int off = 0;
        foreach (byte[] pt in parts) { Buffer.BlockCopy(pt, 0, res, off, pt.Length); off += pt.Length; }
        return res;
    }
}
