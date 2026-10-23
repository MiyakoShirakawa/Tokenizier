using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using BMW.Rheingold.CoreFramework.Contracts;

namespace Bridge.IstaManualAuth
{
    internal static class SfaPlanningGuard
    {
        private sealed class Slot { internal Scope Active; }
        private sealed class Scope
        {
            internal object Session, Context, Data;
            internal string Vin;
            internal Slot Slot;
            internal bool Complete;
            internal object Tokens, Targets;
            internal int CheckedResults;
        }

        private static readonly ConditionalWeakTable<object, Slot> Slots = new ConditionalWeakTable<object, Slot>();

        internal static object Begin(object session)
        {
            if (session == null) throw new InvalidOperationException("无法匹配编程会话。");
            Slot slot = Slots.GetValue(session, delegate(object owner) { return new Slot(); });
            lock (slot) {
                if (slot.Active != null) throw new InvalidOperationException("令牌数据正在处理中。");
                object context = Read(session, "PsdzContext");
                object data = Read(context, "SFASessionData");
                string vin = CurrentVin(session);
                if (data == null || String.IsNullOrWhiteSpace(vin)) throw new InvalidOperationException("无法匹配编程会话。");
                Scope scope = new Scope { Session = session, Context = context, Data = data, Vin = vin, Slot = slot };
                Clear(scope);
                slot.Active = scope;
                return scope;
            }
        }

        internal static void CheckResult(object result, object value)
        {
            Scope scope = Required(value);
            lock (scope.Slot) {
                Verify(scope);
                IBoolResultObject native = result as IBoolResultObject;
                if (native == null || !native.Result) {
                    Clear(scope);
                    string message = native == null ? null : native.ErrorMessage;
                    throw new InvalidOperationException(String.IsNullOrWhiteSpace(message) ? "未能取得令牌数据。" : message);
                }
                object items = Read(result, "ResultObject");
                bool collection = items is IEnumerable && !(items is string);
                if (scope.CheckedResults == 0 ? !collection :
                    scope.CheckedResults == 1 && (HasItems(scope.Tokens) ? !HasItems(items) : items != null && !collection)) {
                    Clear(scope);
                    throw new InvalidOperationException("未取得可用的令牌数据。");
                }
                if (scope.CheckedResults == 0) scope.Tokens = items;
                else if (scope.CheckedResults == 1) scope.Targets = items;
                else throw new InvalidOperationException("令牌目标数据已处理。");
                scope.CheckedResults++;
            }
        }

        internal static void Complete(object value)
        {
            Scope scope = Required(value);
            lock (scope.Slot) {
                Verify(scope);
                if (scope.CheckedResults != 2 ||
                    !Object.ReferenceEquals(Read(scope.Data, "SecureTokens"), scope.Tokens) ||
                    !Object.ReferenceEquals(Read(scope.Data, "TargetFeatures"), scope.Targets) ||
                    HasItems(scope.Tokens) && !HasItems(scope.Targets))
                    throw new InvalidOperationException("未取得完整的令牌目标数据。");
                scope.Complete = true;
            }
        }

        internal static void End(object value)
        {
            if (value == null) return;
            Scope scope = Required(value);
            lock (scope.Slot) {
                if (!Object.ReferenceEquals(scope.Slot.Active, scope)) return;
                try {
                    // A failed calculation must not leave its partially assigned targets for a retry.
                    if (!scope.Complete) Clear(scope);
                }
                finally { scope.Slot.Active = null; }
            }
        }

        private static Scope Required(object value)
        {
            Scope scope = value as Scope;
            if (scope == null) throw new InvalidOperationException("无法匹配编程会话。");
            return scope;
        }

        private static void Verify(Scope scope)
        {
            if (!Object.ReferenceEquals(scope.Slot.Active, scope) || scope.Complete ||
                !Object.ReferenceEquals(Read(scope.Session, "PsdzContext"), scope.Context) ||
                !Object.ReferenceEquals(Read(scope.Context, "SFASessionData"), scope.Data) ||
                !String.Equals(CurrentVin(scope.Session), scope.Vin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("编程会话已改变，请重新取得令牌。");
        }

        private static void Clear(Scope scope)
        {
            // The original TAL and current ECU status belong to the surrounding programming workflow.
            Property(scope.Data, "SecureTokens").SetValue(scope.Data, null, null);
            Property(scope.Data, "TargetFeatures").SetValue(scope.Data, null, null);
        }

        private static string CurrentVin(object session) { return Read(Read(session, "Vehicle"), "VIN17") as string; }
        private static object Read(object owner, string name) { return Property(owner, name).GetValue(owner, null); }
        private static PropertyInfo Property(object owner, string name)
        {
            if (owner == null) throw new InvalidOperationException("无法匹配编程会话。");
            PropertyInfo property = owner.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (property == null || property.GetIndexParameters().Length != 0)
                throw new InvalidOperationException("无法读取编程会话。");
            return property;
        }

        private static bool HasItems(object value)
        {
            IEnumerable items = value as IEnumerable;
            if (items == null || value is string) return false;
            IEnumerator iterator = items.GetEnumerator();
            try { return iterator.MoveNext(); }
            finally { IDisposable disposable = iterator as IDisposable; if (disposable != null) disposable.Dispose(); }
        }
    }
}
