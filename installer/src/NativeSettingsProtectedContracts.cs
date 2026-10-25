using System;
using System.Collections.Generic;

namespace Bridge.SfaPatch
{
    internal sealed partial class NativeSettingsRules
    {
        // All control-flow and exception edges remain in the admitted protected representation.
        private static readonly Dictionary<string,string> ProtectedContracts=new Dictionary<string,string>(StringComparer.Ordinal) {
            {"bool",@"
ldc.i4 10
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B48
ldloc L1
ldstr true
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
ldc.i4 0
ceq
stloc L2
ldc.i4 2
ldc.i4 0
brfalse B4
pop
ldc.i4 0
br B4
ldc.i4 0
ret
ldarg A0
ldarg A1
box System.Boolean
call @add
ldc.i4 4
br B4
ldarg A0
ldnull
ldc.i4 1
call @resolver
stloc L1
ldc.i4 5
ldc.i4 1127669584
brfalse B4
pop
ldc.i4 6
br B4
ldarg A0
ldstr BMW.Rheingold.OnlineMode
callvirt System.Boolean System.String::Equals(System.String)
brtrue B19
ldc.i4 5
ldc.i4 1122958384
brtrue B4
pop
ldc.i4 3
br B4
ldarg A0
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B21
ldc.i4 1
ldc.i4 2071004314
brtrue B4
pop
ldc.i4 1
br B4
ldloc L1
brfalse B80
ldc.i4 8
br B4
call @unittest
brtrue B48
ldc.i4 9
br B4
br B21
ldarg A0
ldloc L2
box System.Boolean
ldc.i4 0
call @store
ldc.i4 3
ldc.i4 0
brtrue B4
pop
ldc.i4 3
br B4
br B21
ldloc L2
ret
ldarg A1
ret
"},
            {"resolver",@"
ldc.i4 1
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B6
ldarg A1
ret
ldloc L1
ret
ldsflda @ignore:System.Nullable`1<System.Boolean>
call System.Boolean System.Nullable`1<System.Boolean>::get_HasValue()
brfalse B143
ldc.i4 9
br B16
ldloc L2
switch dnlib.DotNet.Emit.Instruction[]
br B152
ldloc L3
brtrue B34
ldc.i4 6
br B16
br B118
ldc.i4 16
br B16
leave B8
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brfalse B153
ldc.i4 12
br B16
br B23
ldloc L3
stloc L1
ldc.i4 0
ldc.i4 0
brtrue B16
pop
ldc.i4 0
br B16
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
call System.Globalization.CultureInfo System.Globalization.CultureInfo::get_InvariantCulture()
call System.String System.Convert::ToString(System.Object,System.IFormatProvider)
br B154
call System.Collections.Specialized.NameValueCollection System.Configuration.ConfigurationManager::get_AppSettings()
ldarg A0
callvirt System.String System.Collections.Specialized.NameValueCollection::get_Item(System.String)
stloc L4
ldc.i4 6
br B55
switch dnlib.DotNet.Emit.Instruction[]
br B80
leave B8
ldloc L4
call System.Boolean System.String::IsNullOrEmpty(System.String)
brfalse B76
ldc.i4 2
ldc.i4 715834333
brtrue B55
pop
ldc.i4 0
br B55
br B88
ldloc L4
stloc L1
ldc.i4 0
ldc.i4 0
brtrue B55
pop
ldc.i4 1
br B55
ldarg A2
brtrue B80
ldc.i4 7
br B55
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldstr @text
callvirt @setOrigin
ldc.i4 5
br B55
br B68
leave B194
stloc L5
ldc.i4 1
ldc.i4 1606691736
brtrue B96
pop
ldc.i4 1
br B96
switch dnlib.DotNet.Emit.Instruction[]
br B117
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L5
stelem.ref
call @warning
ldc.i4 0
ldc.i4 1005727451
brtrue B96
pop
ldc.i4 0
br B96
leave B194
ldsflda @ignore:System.Nullable`1<System.Boolean>
call System.Boolean System.Nullable`1<System.Boolean>::get_Value()
brtrue B23
ldc.i4 5
br B16
ldarg A1
br B154
ldsfld @master:System.Boolean
brtrue B158
ldc.i4 4
stloc L2
br B15
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt System.Boolean System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::ContainsKey(System.String)
brtrue B26
ldc.i4 14
br B16
ldstr BMW.Rheingold.IGNORE.REGKEYS
ldc.i4 0
call @bool
newobj System.Void System.Nullable`1<System.Boolean>::.ctor(System.Boolean)
stsfld @ignore:System.Nullable`1<System.Boolean>
ldc.i4 2
br B16
ldc.i4 0
newobj System.Void System.Nullable`1<System.Boolean>::.ctor(System.Boolean)
stsfld @ignore:System.Nullable`1<System.Boolean>
ldc.i4 18
ldc.i4 529229571
brtrue B16
pop
ldc.i4 13
br B16
leave B8
ldnull
stloc L1
ldc.i4 3
stloc L2
br B15
ldstr @path
ldarg A0
ldarg A2
call @registry
dup
brfalse B165
br B187
pop
ldc.i4 13
ldc.i4 0
brtrue B16
pop
ldc.i4 15
br B16
ldstr @path
ldarg A0
ldarg A2
call @registry
dup
brfalse B179
br B187
pop
ldc.i4 11
stloc L2
br B15
ldstr @path
ldarg A0
ldarg A2
call @registry
stloc L3
ldc.i4 3
ldc.i4 562924829
brfalse B16
pop
ldc.i4 13
br B16
leave B6
stloc L6
ldc.i4 0
ldc.i4 2109909319
brfalse B202
pop
ldc.i4 0
br B202
switch dnlib.DotNet.Emit.Instruction[]
br B204
ldstr @text
ldloc L6
call @error
ldc.i4 1
ldc.i4 1960602054
brtrue B202
pop
ldc.i4 0
br B202
leave B6
EH Catch 49 89 89 118 System.Exception
EH Catch 10 195 195 214 System.Exception
"},
            {"registry",@"
ldc.i4 1
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B195
ldarg A0
ldarg A1
ldnull
call System.Object Microsoft.Win32.Registry::GetValue(System.String,System.String,System.Object)
stloc L1
ldc.i4 17
ldc.i4 0
brtrue B18
pop
ldc.i4 17
br B18
ldloc L2
switch dnlib.DotNet.Emit.Instruction[]
br B33
ldloc L3
stloc L4
ldc.i4 12
br B18
ldloc L1
brtrue B124
ldc.i4 26
br B18
br B154
ldnull
stloc L4
ldc.i4 11
br B18
ldarg A2
brfalse B77
ldc.i4 10
ldc.i4 0
brfalse B18
pop
ldc.i4 3
br B18
leave B195
ldloc L1
isinst System.String
stloc L5
ldc.i4 22
br B18
ldc.i4 0
stloc L6
ldc.i4 9
br B18
ldloc L3
ldloc L7
call System.String System.String::Concat(System.String,System.String)
stloc L3
ldc.i4 3
br B18
ldloc L8
brfalse B29
ldc.i4 2
ldc.i4 1815954192
brfalse B18
pop
ldc.i4 24
br B18
br B142
ldarg A2
brfalse B20
ldc.i4 19
br B18
ldloc L9
ldloc L6
ldelem.ref
stloc L7
ldc.i4 25
stloc L2
br B17
ldloc L3
stloc L4
ldc.i4 23
br B18
ldloc L6
ldc.i4 1
add
stloc L6
ldc.i4 15
br B18
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A1
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A0
callvirt @setOrigin
ldc.i4 27
br B18
br B29
ldloc L3
call System.Boolean System.String::IsNullOrEmpty(System.String)
brfalse B66
ldc.i4 1
ldc.i4 0
brtrue B18
pop
ldc.i4 8
br B18
ldloc L5
stloc L3
ldc.i4 0
ldc.i4 0
brtrue B18
pop
ldc.i4 1
br B18
ldloc L5
brfalse B142
ldc.i4 16
br B18
ldloc L8
stloc L9
ldc.i4 21
ldc.i4 1039294074
brtrue B18
pop
ldc.i4 18
br B18
ldsfld System.String System.String::Empty
stloc L3
ldc.i4 2
ldc.i4 0
brtrue B18
pop
ldc.i4 2
br B18
leave B195
ldloc L3
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B29
ldc.i4 0
ldc.i4 0
brtrue B18
pop
ldc.i4 0
br B18
ldloc L1
isinst System.String[]
stloc L8
ldc.i4 5
br B18
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A1
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A0
callvirt @setOrigin
ldc.i4 20
br B18
ldloc L6
ldloc L9
ldlen
conv.i4
blt B70
ldc.i4 4
br B18
leave B195
stloc L10
ldc.i4 0
ldc.i4 0
brtrue B169
pop
ldc.i4 0
br B169
switch dnlib.DotNet.Emit.Instruction[]
br B179
ldnull
stloc L4
ldc.i4 1
ldc.i4 102407898
brtrue B169
pop
ldc.i4 0
br B169
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A1
stelem.ref
dup
ldc.i4 1
ldloc L10
stelem.ref
call @warning
ldc.i4 2
br B169
leave B195
ldloc L4
ret
EH Catch 6 162 162 195 System.Exception
"},
            {"add",@"
ldc.i4 3
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B19
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
ldarg A1
ldnull
newobj @valueCtor
callvirt System.Void System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::set_Item(System.String,$V)
ldc.i4 0
ldc.i4 1209599110
brfalse B4
pop
ldc.i4 0
br B4
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt System.Boolean System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::ContainsKey(System.String)
brfalse B7
ldc.i4 0
ldc.i4 0
brtrue B4
pop
ldc.i4 2
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setDefault
ldc.i4 1
ldc.i4 0
brtrue B4
pop
ldc.i4 1
br B4
"},
            {"store",@"
ldc.i4 7
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B95
ldloc L1
ldloc L2
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
brtrue B13
ldc.i4 32
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brfalse B287
ldc.i4 31
br B4
ldarg A0
ldarg A1
call @obfuscate
stloc L2
ldc.i4 17
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldc.i4 1
callvirt @setLogged
ldc.i4 20
ldc.i4 0
brtrue B4
pop
ldc.i4 24
br B4
ldstr @text
ldstr @text
ldc.i4 4
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L1
stelem.ref
dup
ldc.i4 2
ldloc L2
stelem.ref
dup
ldc.i4 3
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ldc.i4 5
ldc.i4 0
brtrue B4
pop
ldc.i4 16
br B4
ldstr @text
ldstr @text
ldc.i4 3
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldloc L1
stelem.ref
dup
ldc.i4 2
ldloc L2
stelem.ref
call @log
ldc.i4 3
br B4
ldarg A2
brtrue B227
ldc.i4 3
ldc.i4 0
brtrue B4
pop
ldc.i4 6
br B4
ret
ldarg A1
brfalse B166
ldc.i4 2
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setValue
ldc.i4 13
br B4
ldarg A1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getDefault
callvirt System.Boolean System.Object::Equals(System.Object)
brtrue B152
ldc.i4 3
ldc.i4 141716201
brfalse B4
pop
ldc.i4 5
br B4
ldarg A1
brfalse B152
ldc.i4 20
ldc.i4 728421569
brtrue B4
pop
ldc.i4 0
br B4
br B96
ldloc L1
ldloc L2
ldc.i4 5
call System.Int32 System.String::Compare(System.String,System.String,System.StringComparison)
brtrue B219
ldc.i4 8
ldc.i4 1906942365
brtrue B4
pop
ldc.i4 5
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B152
ldc.i4 10
ldc.i4 0
brtrue B4
pop
ldc.i4 21
br B4
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldc.i4 1
callvirt @setLogged
ldc.i4 10
ldc.i4 0
brfalse B4
pop
ldc.i4 1
br B4
br B120
br B152
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brfalse B152
ldc.i4 26
stloc L0
br B3
ldstr @text
ldstr @text
ldc.i4 4
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldarg A0
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
call @obfuscate
stelem.ref
dup
ldc.i4 2
ldarg A0
ldarg A1
call @obfuscate
stelem.ref
dup
ldc.i4 3
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ldc.i4 12
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
ldarg A1
callvirt @setValue
ldc.i4 3
ldc.i4 1037646316
brfalse B4
pop
ldc.i4 25
br B4
br B287
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B152
ldc.i4 9
br B4
ldarg A1
brfalse B260
ldc.i4 23
ldc.i4 0
brfalse B4
pop
ldc.i4 10
br B4
ldarg A0
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getDefault
call @obfuscate
stloc L1
ldc.i4 1
ldc.i4 455797290
brtrue B4
pop
ldc.i4 1
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
call System.Boolean System.String::IsNullOrEmpty(System.String)
brtrue B152
ldc.i4 6
ldc.i4 0
brtrue B4
pop
ldc.i4 18
br B4
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
brfalse B120
ldc.i4 28
br B4
ret
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getLogged
brtrue B152
ldc.i4 22
br B4
br B268
ldarg A1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getValue
callvirt System.Boolean System.Object::Equals(System.Object)
brtrue B152
ldc.i4 29
br B4
br B296
ret
ldarg A1
isinst System.Boolean
brfalse B219
ldc.i4 14
ldc.i4 0
brtrue B4
pop
ldc.i4 14
br B4
ldstr @text
ldstr @text
ldc.i4 2
newarr System.Object
dup
ldc.i4 0
ldarg A0
stelem.ref
dup
ldc.i4 1
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldarg A0
callvirt $V System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::get_Item(System.String)
callvirt @getOrigin
stelem.ref
call @log
ldc.i4 0
ldc.i4 1730981511
brtrue B4
pop
ldc.i4 0
br B4
"},
            {"unittest",@"
ldsfld @aux3:System.Boolean
ret
"},
            {"getValue",@"
br B1
ldarg A0
ldfld @aux4:System.Object
ret
"},
            {"setOrigin",@"
br B1
ldc.i4 1
stloc L0
br B4
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B16
ldarg A0
ldarg A1
stfld @aux5:System.String
ldc.i4 0
ldc.i4 0
brfalse B5
pop
ldc.i4 0
br B5
ret
"},
            {"setDefault",@"
br B1
ldc.i4 4
stloc L0
br B4
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B22
ldarg A0
ldc.i4 0
call @setLogged
ldc.i4 2
stloc L0
br B4
ret
br B13
ldarg A0
ldfld @aux6:System.Object
ldarg A1
call System.Boolean System.Object::Equals(System.Object,System.Object)
brfalse B22
ldc.i4 3
br B5
ldarg A0
ldarg A1
stfld @aux6:System.Object
ldc.i4 1
ldc.i4 1039294074
brtrue B5
pop
ldc.i4 1
br B5
"},
            {"valueCtor",@"
br B1
call @startup24
br B3
call @startup26
br B5
ldarg A0
call System.Void System.Object::.ctor()
ldc.i4 0
ldc.i4 0
brfalse B13
pop
ldc.i4 0
br B13
switch dnlib.DotNet.Emit.Instruction[]
br B15
ldarg A0
ldarg A1
call @setValue
ldc.i4 2
br B13
ldarg A0
ldarg A2
call @setOrigin
ldc.i4 1
ldc.i4 1598027636
brtrue B13
pop
ldc.i4 1
br B13
ret
"},
            {"setValue",@"
br B1
ldc.i4 1
stloc L0
br B4
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B7
ret
ldarg A0
ldarg A1
stfld @aux4:System.Object
ldc.i4 0
ldc.i4 2007834475
brfalse B5
pop
ldc.i4 0
br B5
"},
            {"getOrigin",@"
br B1
ldarg A0
ldfld @aux5:System.String
ret
"},
            {"getDefault",@"
br B1
ldarg A0
ldfld @aux6:System.Object
ret
"},
            {"getLogged",@"
br B1
ldarg A0
ldfld @aux7:System.Boolean
ret
"},
            {"setLogged",@"
br B1
ldc.i4 1
stloc L0
br B4
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B16
ldarg A0
ldarg A1
stfld @aux7:System.Boolean
ldc.i4 0
ldc.i4 482966634
brtrue B5
pop
ldc.i4 0
br B5
ret
"},
            {"setup",@"
ldc.i4 0
stsfld @master:System.Boolean
ldsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
callvirt System.Void System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::Clear()
ldarg A0
callvirt System.Collections.Generic.IEnumerator`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>> System.Collections.Generic.IEnumerable`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>>::GetEnumerator()
stloc L0
br B16
ldloc L0
callvirt System.Collections.Generic.KeyValuePair`2<System.String,System.String> System.Collections.Generic.IEnumerator`1<System.Collections.Generic.KeyValuePair`2<System.String,System.String>>::get_Current()
stloc L1
ldloca L1
call System.String System.Collections.Generic.KeyValuePair`2<System.String,System.String>::get_Key()
ldloca L1
call System.String System.Collections.Generic.KeyValuePair`2<System.String,System.String>::get_Value()
call @add
ldloc L0
callvirt System.Boolean System.Collections.IEnumerator::MoveNext()
brtrue B8
leave B25
ldloc L0
brfalse B24
ldloc L0
callvirt System.Void System.IDisposable::Dispose()
endfinally
ldstr @text
ldc.i4 0
call @bool
stsfld @aux8:System.Boolean
ldstr @text
ldc.i4 0
call @bool
stsfld @aux9:System.Boolean
ldstr @text
call @stringReader
call @stringSetter
ret
EH Finally 7 20 20 25
"},
            {"initializer",@"
ldc.i4 6
stloc L0
br B3
ldloc L0
switch dnlib.DotNet.Emit.Instruction[]
br B48
ldc.i4 1
stsfld @aux10:System.Boolean
ldc.i4 4
br B4
ldstr @text
ldstr @text
ldc.i4 1
newarr System.Object
dup
ldc.i4 0
call @operation
box $Operation
stelem.ref
call @log
ldc.i4 4
ldc.i4 2878070
brfalse B4
pop
ldc.i4 8
br B4
ldc.i4 1
stsfld @master:System.Boolean
ldc.i4 2
br B4
call @startup24
ldc.i4 0
ldc.i4 601303688
brfalse B4
pop
ldc.i4 0
br B4
newobj System.Void System.Collections.Concurrent.BlockingCollection`1<BMW.Rheingold.CoreFramework.LogValue>::.ctor()
stsfld @aux11:System.Collections.Concurrent.BlockingCollection`1<BMW.Rheingold.CoreFramework.LogValue>
ldc.i4 3
br B4
newobj System.Void System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>::.ctor()
stsfld @current:System.Collections.Concurrent.ConcurrentDictionary`2<System.String,$V>
ldc.i4 7
br B4
call @startup25
ldc.i4 5
br B4
call @startup26
ldc.i4 1
ldc.i4 2077872007
brtrue B4
pop
ldc.i4 1
br B4
ret
"},
            {"ignoreSetter",@"
ldarg A0
stsfld @ignore:System.Nullable`1<System.Boolean>
ret
"}
        };
    }
}
