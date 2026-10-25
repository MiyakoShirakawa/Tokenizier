using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace Bridge.SfaPatch
{
    internal static class NativeSettingsDependency
    {
        private static readonly object Gate=new object();
        private static bool initialized;
        private static Assembly parser;
        internal static void Initialize()
        {
            lock(Gate) {
                if(initialized) return;
                AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
                initialized=true;
            }
        }
        private static Assembly Resolve(object sender,ResolveEventArgs args)
        {
            if(new AssemblyName(args.Name).Name!="dnlib") return null;
            lock(Gate) {
                if(parser!=null) return parser;
                using(var input=typeof(NativeSettingsDependency).Assembly.GetManifestResourceStream("Bridge.SfaPatch.dnlib.dll")) {
                    if(input==null) throw new InvalidDataException("设置检查组件缺失，请重新获取安装程序。");
                    using(var output=new MemoryStream()) {
                        input.CopyTo(output);byte[] bytes=output.ToArray();
                        using(var sha=SHA256.Create()) if(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant()!="97ef5328d1d1703924c48d9cd1d45b7227fe3836e116dcded623b6a0dbd52c23") throw new InvalidDataException("设置检查组件校验失败，请重新获取安装程序。");
                        // Only the bundled metadata parser is loaded; vendor inputs remain byte arrays.
                        parser=Assembly.Load(bytes);return parser;
                    }
                }
            }
        }
    }
}
