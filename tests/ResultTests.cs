using System;
using System.IO;
using System.Text;
using Bridge.IstaManualAuth;
using BMW.Rheingold.CoreFramework.Contracts;

internal static class ResultTests
{
    private const string Vin = "TEST0000000000000";
    private static int count;
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        count++; Console.WriteLine("PASS " + label);
    }

    private static AuthRequest Prepare(TokenReplyRegistry registry, CaptureStore store, object owner, object scope, bool import)
    {
        string requestText = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin\",\"Features\":[{\"Feature\":\"1\",\"DiagnosisAddress\":\"18\"}]}]}";
        string replyText = "{\"VIN17\":\"" + Vin + "\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"1\",\"DiagnosisAddress\":\"18\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
        AuthRequest request = AuthRequest.Create("SecureToken", requestText, Encoding.UTF8.GetBytes(requestText), Vin, "request.json");
        registry.Reserve(owner, request, Vin);
        string export = registry.Attach(owner, store.Save(request, replyText));
        string native = Path.Combine(export, "request.json");
        File.WriteAllBytes(native, request.PayloadBytes);
        registry.Confirm(owner, export, native);
        registry.FinishCapture(owner, export, true);
        if (import) {
            string path;
            Check(registry.TryAcquire(owner, delegate { return Vin; }, out path, scope), "synthetic request acquires original reply before native result");
            registry.SelectionFinished(path, true);
            registry.CheckParser(owner, path, delegate { return Vin; }, true);
            registry.CheckParser(owner, path, delegate { return Vin; }, false);
            registry.Release(path);
            Check(!File.Exists(path), "plaintext removed before write result is presented");
        }
        return request;
    }

    private static BoolResultObject Result(bool accepted)
    {
        return new BoolResultObject { Result = accepted, ErrorCode = accepted ? "" : "AST00011",
            ErrorCodeInt = accepted ? 0 : 5, ErrorMessage = accepted ? "" : "Server response: Need authentication",
            Context = "Synthetic native result", Time = new DateTime(2026, 10, 22, 0, 0, 0, DateTimeKind.Utc), StatusCode = 401 };
    }

    internal static int Run(string root)
    {
        count = 0;
        Sec4DiagPresentation();
        object scopedOwner = new object();
        object outer = NativeTokenImportScope.Begin(scopedOwner);
        object nested = NativeTokenImportScope.Begin(scopedOwner);
        Check(!Object.ReferenceEquals(outer, nested) && Object.ReferenceEquals(NativeTokenImportScope.Current(scopedOwner), nested),
            "nested imports of the same session have distinct invocation identities");
        NativeTokenImportScope.End(nested);
        Check(Object.ReferenceEquals(NativeTokenImportScope.Current(scopedOwner), outer),
            "ending a nested import restores the outer invocation");
        bool otherThreadHasNoScope = false;
        System.Threading.Thread thread = new System.Threading.Thread(delegate() {
            otherThreadHasNoScope = NativeTokenImportScope.Current(scopedOwner) == null;
        });
        thread.Start(); thread.Join();
        Check(otherThreadHasNoScope, "an unrelated thread cannot inherit an import invocation");
        NativeTokenImportScope.End(outer);
        Check(NativeTokenImportScope.Current(scopedOwner) == null, "terminal import cleanup clears the invocation scope");
        CaptureStore store = new CaptureStore(Path.Combine(root, "result-sessions"));
        using (TokenReplyRegistry registry = new TokenReplyRegistry(store, Path.Combine(root, "result-work"))) {
            object owner = new object(); object scope = new object();
            AuthRequest request = Prepare(registry, store, owner, scope, false);
            int displayed = 0;
            Action<AuthRequest, NativeResultData> show = delegate { displayed++; };
            Check(!NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, Result(true), show) && displayed == 0,
                "format preparation and encrypted save cannot display authentication success");
            string path;
            registry.TryAcquire(owner, delegate { return Vin; }, out path, scope);
            registry.SelectionFinished(path, true);
            registry.CheckParser(owner, path, delegate { return Vin; }, true);
            registry.CheckParser(owner, path, delegate { return Vin; }, false);
            registry.Release(path);
            Check(!NativeResultPresenter.TryPresent(registry, owner, new object(), delegate { return Vin; }, Result(false), show) && displayed == 0,
                "a competing import in the same session cannot steal the earlier request result");
            BoolResultObject rejected = Result(false);
            Check(NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, rejected,
                delegate(AuthRequest bound, NativeResultData data) {
                    displayed++;
                    Check(bound == request && !data.Accepted, "native failure remains bound to the exact captured request");
                    Check(data.ErrorCode == rejected.ErrorCode && data.ErrorCodeInt == rejected.ErrorCodeInt &&
                        data.ErrorMessage == rejected.ErrorMessage && data.Context == rejected.Context &&
                        data.Time == rejected.Time && data.StatusCode == rejected.StatusCode,
                        "original native error code message context time and status are preserved");
                }), "native final failure is presented");
            Check(!rejected.Result && rejected.ErrorCode == "AST00011" && rejected.StatusCode == 401,
                "presenting native failure does not modify its return object");
            Check(!NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, rejected, show) && displayed == 1,
                "native terminal result can be presented only once");

            AuthRequest next = Prepare(registry, store, owner, scope, true);
            Check(NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, Result(true),
                delegate(AuthRequest bound, NativeResultData data) {
                    Check(bound == next && data.Accepted, "only native final true supplies the passed result");
                }), "native successful token import is presented");

            Prepare(registry, store, owner, scope, true);
            Check(!NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, new object(), show),
                "unknown result shape cannot supply a verdict");
            BoolResultObject cancelled = Result(false); cancelled.ErrorCode = "ERR00004"; cancelled.ErrorCodeInt = 12;
            cancelled.ErrorMessage = "Action canceled by the user.";
            Check(NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, cancelled,
                delegate(AuthRequest bound, NativeResultData data) {
                    Check(!data.Accepted && data.ErrorCode == "ERR00004" && data.ErrorMessage == cancelled.ErrorMessage,
                        "native cancellation is not fabricated as a server authentication error");
                }), "native cancelled import has a failed verdict");

            Prepare(registry, store, owner, scope, true);
            Check(!NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return "TEST0000000000001"; }, Result(true),
                delegate { throw new Exception("Wrong VIN must not show success"); }),
                "VIN change cannot present green success for the previous vehicle");
            Prepare(registry, store, owner, scope, true);
            Check(!NativeResultPresenter.TryPresent(registry, owner, scope, delegate { return Vin; }, Result(false),
                delegate { throw new IOException("Synthetic UI unavailable"); }),
                "presentation failure returns control to the original ISTA popup");
            Check(!NativeResultPresenter.TryPresent(registry, new object(), scope, delegate { throw new Exception("No context read"); }, Result(true), show),
                "independent native import keeps its original presentation");
        }
        return count;
    }

    private static void Sec4DiagPresentation()
    {
        BoolResultObject final = new BoolResultObject { Result = true };
        BoolResultObject attempt = new BoolResultObject { Result = true };
        Sec4DiagResultCompletion completion = new Sec4DiagResultCompletion(null, final, attempt, true);
        Check(NativeResultData.ReadSec4Diag(completion).Accepted,
            "Sec4Diag clean final result with matching authorization proof permits green");
        completion = new Sec4DiagResultCompletion(null, final, attempt, false);
        Check(NativeResultData.ReadSec4Diag(completion) == null,
            "Sec4Diag clean native return without authorization proof supplies no invented verdict");
        final.ErrorCode = "Exception"; final.ErrorCodeInt = 5;
        final.ErrorMessage = "Synthetic native exception message"; final.Context = "Synthetic final";
        final.Time = new DateTime(2026, 10, 22, 1, 2, 3, DateTimeKind.Utc); final.StatusCode = 401;
        NativeResultData data = NativeResultData.ReadSec4Diag(completion);
        Check(!data.Accepted && data.ReturnedResult && final.Result,
            "Sec4Diag original true plus native error displays red without changing its true return");
        Check(data.ErrorCode == final.ErrorCode && data.ErrorCodeInt == final.ErrorCodeInt &&
            data.ErrorMessage == final.ErrorMessage && data.Context == final.Context &&
            data.Time == final.Time && data.StatusCode == final.StatusCode,
            "Sec4Diag final error retains all native result fields exactly");
        final = new BoolResultObject { Result = true };
        completion = new Sec4DiagResultCompletion(null, final, attempt, false);
        attempt.ErrorCode = "Sec4CN-Gateway"; attempt.ErrorMessage = "ZGW repair required";
        data = NativeResultData.ReadSec4Diag(completion);
        Check(!data.Accepted && data.ErrorCode == "Sec4CN-Gateway" && data.ErrorMessage == "ZGW repair required" && attempt.Result,
            "Sec4Diag latest attempt native gateway error is retained when outer result is clean true");
        final.Result = false; final.ErrorCodeInt = 1; final.ErrorCode = "Sec4DiagError";
        final.ErrorMessage = "Synthetic native cancellation";
        data = NativeResultData.ReadSec4Diag(completion);
        Check(!data.Accepted && data.ErrorCode == "Sec4DiagError" && data.ErrorMessage == final.ErrorMessage,
            "Sec4Diag final native failure takes precedence over an earlier attempt error");
        final.ErrorCode = ""; final.ErrorCodeInt = 0;
        Check(!NativeResultData.ReadSec4Diag(completion).Accepted,
            "Sec4Diag native false remains red even when native error code is zero");
        completion = new Sec4DiagResultCompletion(null, new object(), attempt, false);
        Check(NativeResultData.ReadSec4Diag(completion) == null,
            "Sec4Diag unknown final return shape cannot supply green or a fabricated error");
        completion = new Sec4DiagResultCompletion(null, new BoolResultObject { Result = true }, null, false);
        Check(NativeResultData.ReadSec4Diag(completion) == null && NativeResultData.ReadSec4Diag(null) == null,
            "Sec4Diag missing actual attempt or completion supplies no verdict");
    }
}
