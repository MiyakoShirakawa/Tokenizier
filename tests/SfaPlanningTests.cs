using System;
using System.Collections;
using BMW.Rheingold.CoreFramework.Contracts;
using Bridge.IstaManualAuth;

internal static class SfaPlanningTests
{
    private static int count;
    private sealed class Vehicle { public string VIN17 { get; set; } }
    private sealed class Data
    {
        public object SecureTokens { get; set; }
        public object TargetFeatures { get; set; }
        public object CurrentFeatures { get; set; }
    }
    private sealed class Context
    {
        public Data SFASessionData { get; set; }
        public object Tal { get; set; }
    }
    private sealed class Session
    {
        public Vehicle Vehicle { get; set; }
        public Context PsdzContext { get; set; }
    }
    private static Session NewSession()
    {
        return new Session { Vehicle = new Vehicle { VIN17 = "TEST0000000000000" },
            PsdzContext = new Context { Tal = new object(), SFASessionData = new Data {
                SecureTokens = new[] { "previous token" }, TargetFeatures = new[] { "previous target" }, CurrentFeatures = new object() } } };
    }
    private static BoolResultObject<object> Result(object items, bool success = true)
    {
        return new BoolResultObject<object> { Result = success, ResultObject = items, ErrorCode = "", ErrorMessage = "" };
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        count++; Console.WriteLine("PASS " + name);
    }
    private static void Reject(Action action, string name)
    {
        bool rejected = false;
        try { action(); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, name);
    }
    internal static int Run()
    {
        count = 0;
        Session session = NewSession(); Data data = session.PsdzContext.SFASessionData;
        object tal = session.PsdzContext.Tal, current = data.CurrentFeatures;
        object scope = SfaPlanningGuard.Begin(session);
        Check(data.SecureTokens == null && data.TargetFeatures == null, "SFA retry clears only prior target data before collecting");
        Check(Object.ReferenceEquals(tal, session.PsdzContext.Tal) && Object.ReferenceEquals(current, data.CurrentFeatures), "SFA guard preserves the original TAL and current ECU status");
        Reject(delegate { SfaPlanningGuard.Begin(session); }, "overlapping planning attempts cannot take ownership of the same session");
        BoolResultObject<object> failure = Result(new[] { "partial" }, false); failure.ErrorMessage = "native failure";
        Reject(delegate { SfaPlanningGuard.CheckResult(failure, scope); }, "native failure blocks continuation even with a partial result");
        Check(!failure.Result && failure.ErrorMessage == "native failure" && failure.ResultObject != null, "guard does not rewrite the native failure object");
        SfaPlanningGuard.End(scope);
        scope = SfaPlanningGuard.Begin(session);
        Reject(delegate { SfaPlanningGuard.CheckResult(Result(new object[0], false), scope); }, "native failure with an empty payload is never treated as a no-op success");
        SfaPlanningGuard.End(scope);

        foreach (object invalid in new object[] { null, "not a collection" }) {
            scope = SfaPlanningGuard.Begin(session);
            Reject(delegate { SfaPlanningGuard.CheckResult(Result(invalid), scope); }, "null or invalid successful token payload cannot become a plan");
            SfaPlanningGuard.End(scope);
        }
        scope = SfaPlanningGuard.Begin(session);
        BoolResultObject<object> tokens = Result(new[] { "token" });
        SfaPlanningGuard.CheckResult(tokens, scope); data.SecureTokens = tokens.ResultObject;
        Reject(delegate { SfaPlanningGuard.CheckResult(Result(null, false), scope); }, "failed target calculation rejects an already assigned token collection");
        Check(data.SecureTokens == null && data.TargetFeatures == null, "failed target calculation clears partial data");
        SfaPlanningGuard.End(scope);

        foreach (object emptyTarget in new object[] { null, new object[0], new[] { "native target" } }) {
            data.SecureTokens = new[] { "previous token" }; data.TargetFeatures = new[] { "previous target" };
            scope = SfaPlanningGuard.Begin(session);
            BoolResultObject<object> emptyTokens = Result(new object[0]);
            SfaPlanningGuard.CheckResult(emptyTokens, scope); data.SecureTokens = emptyTokens.ResultObject;
            SfaPlanningGuard.CheckResult(Result(emptyTarget), scope); data.TargetFeatures = emptyTarget;
            SfaPlanningGuard.Complete(scope); SfaPlanningGuard.End(scope);
            Check(Object.ReferenceEquals(data.SecureTokens, emptyTokens.ResultObject) && Object.ReferenceEquals(data.TargetFeatures, emptyTarget),
                "native successful empty package replaces stale data without blocking a no-op plan");
        }
        foreach (object missingTarget in new object[] { null, new object[0] }) {
            scope = SfaPlanningGuard.Begin(session);
            SfaPlanningGuard.CheckResult(tokens, scope); data.SecureTokens = tokens.ResultObject;
            Reject(delegate { SfaPlanningGuard.CheckResult(Result(missingTarget), scope); }, "nonempty tokens require a nonempty native target result");
            SfaPlanningGuard.End(scope);
            Check(data.SecureTokens == null && data.TargetFeatures == null, "missing target cleans the incomplete nonempty plan");
        }

        scope = SfaPlanningGuard.Begin(session); data.SecureTokens = new[] { "partial token" };
        SfaPlanningGuard.End(scope);
        Check(data.SecureTokens == null && data.TargetFeatures == null, "cancellation or exception finally clears an uncompleted attempt");
        scope = SfaPlanningGuard.Begin(session);
        session.Vehicle.VIN17 = "OTHER000000000000";
        Reject(delegate { SfaPlanningGuard.CheckResult(Result(new[] { "token" }), scope); }, "changed vehicle rejects a late native reply");
        SfaPlanningGuard.End(scope); session.Vehicle.VIN17 = "TEST0000000000000";

        scope = SfaPlanningGuard.Begin(session);
        Data replacement = new Data { SecureTokens = new[] { "replacement" }, TargetFeatures = new[] { "replacement target" } };
        session.PsdzContext.SFASessionData = replacement;
        Reject(delegate { SfaPlanningGuard.CheckResult(Result(new[] { "token" }), scope); }, "replaced SFA data rejects a late reply");
        SfaPlanningGuard.End(scope);
        Check(replacement.SecureTokens != null && replacement.TargetFeatures != null, "old attempt cleanup cannot clear replacement session data");

        scope = SfaPlanningGuard.Begin(session);
        Reject(delegate { SfaPlanningGuard.Complete(scope); }, "completion requires both assigned native collections");
        SfaPlanningGuard.CheckResult(tokens, scope); replacement.SecureTokens = tokens.ResultObject;
        BoolResultObject<object> targets = Result(new[] { "target" });
        SfaPlanningGuard.CheckResult(targets, scope); replacement.TargetFeatures = targets.ResultObject;
        SfaPlanningGuard.Complete(scope); SfaPlanningGuard.End(scope);
        Check(Object.ReferenceEquals(replacement.SecureTokens, tokens.ResultObject) && Object.ReferenceEquals(replacement.TargetFeatures, targets.ResultObject), "completed plan retains the exact native collections");
        Reject(delegate { SfaPlanningGuard.CheckResult(tokens, scope); }, "closed planning scope cannot accept another result");
        SfaPlanningGuard.End(scope);
        Session other = NewSession(); object otherScope = SfaPlanningGuard.Begin(other);
        scope = SfaPlanningGuard.Begin(session);
        Check(other.PsdzContext.SFASessionData.SecureTokens == null && session.PsdzContext.SFASessionData.SecureTokens == null, "independent sessions can plan independently");
        SfaPlanningGuard.End(scope); SfaPlanningGuard.End(otherScope); SfaPlanningGuard.End(null);
        return count;
    }
}
