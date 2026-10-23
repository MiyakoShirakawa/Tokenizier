using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Bridge.SfaPatch
{
    // Resolve each component without following links and mutate only relative to retained directory handles.
    public sealed class PathGuard : IDisposable
    {
        private readonly Dictionary<string,SafeFileHandle> handles = new Dictionary<string,SafeFileHandle>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> order = new List<string>();
        [StructLayout(LayoutKind.Sequential)]
        private struct FileInfo
        {
            internal uint Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Creation, Access, Write;
            internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll", SetLastError=true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInfo info);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl,uint revision,out IntPtr descriptor,out uint size);
        [DllImport("advapi32.dll",SetLastError=true)]
        private static extern bool GetSecurityDescriptorSacl(IntPtr descriptor,out bool present,out IntPtr sacl,out bool defaulted);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
        private static extern uint SetNamedSecurityInfo(string path,int type,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [StructLayout(LayoutKind.Sequential)]
        private struct SecurityAttributes {internal int Length;internal IntPtr Descriptor;internal int Inherit;}
        [DllImport("kernel32.dll",EntryPoint="CreateDirectoryW",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool CreatePrivate(string path,ref SecurityAttributes attributes);
        public static void CreatePrivateDirectory(string path)
        {
            IntPtr descriptor;uint size;
            if(!ConvertStringSecurityDescriptorToSecurityDescriptor("O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)",1,out descriptor,out size)) throw new Win32Exception();
            try {
                SecurityAttributes attributes=new SecurityAttributes {Length=Marshal.SizeOf(typeof(SecurityAttributes)),Descriptor=descriptor};
                if(!CreatePrivate(path,ref attributes)) throw new IOException("Cannot create private workspace.",new Win32Exception());
            } finally {LocalFree(descriptor);}
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct IoStatus {internal IntPtr Status;internal UIntPtr Information;}
        [DllImport("ntdll.dll")]
        private static extern int NtSetInformationFile(SafeFileHandle file,out IoStatus status,IntPtr information,uint length,int kind);
        [DllImport("ntdll.dll")] private static extern uint RtlNtStatusToDosError(int status);
        [DllImport("advapi32.dll",SetLastError=true)]
        private static extern bool GetKernelObjectSecurity(SafeFileHandle handle,uint information,byte[] descriptor,uint length,out uint needed);
        [DllImport("advapi32.dll",SetLastError=true)]
        private static extern uint SetSecurityInfo(SafeFileHandle handle,int kind,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
        [DllImport("advapi32.dll",SetLastError=true)]
        private static extern bool GetSecurityDescriptorDacl(IntPtr descriptor,out bool present,out IntPtr dacl,out bool defaulted);
        [DllImport("advapi32.dll",SetLastError=true)]
        private static extern bool GetSecurityDescriptorControl(byte[] descriptor,out ushort control,out uint revision);

        [StructLayout(LayoutKind.Sequential)]
        private struct UnicodeString {internal ushort Length,Maximum;internal IntPtr Buffer;}
        [StructLayout(LayoutKind.Sequential)]
        private struct ObjectAttributes {internal int Length;internal IntPtr Root,Name;internal uint Attributes;internal IntPtr Security,Qos;}
        [DllImport("ntdll.dll")]
        private static extern int NtCreateFile(out SafeFileHandle file,uint access,ref ObjectAttributes attributes,out IoStatus status,
            IntPtr allocation,uint fileAttributes,uint share,uint disposition,uint options,IntPtr ea,uint eaLength);

        private SafeFileHandle Relative(string path,uint access,uint disposition,bool directory,IntPtr security=default(IntPtr))
        {
            string full=Path.GetFullPath(path),parent=Path.GetDirectoryName(full),leaf=Path.GetFileName(full);
            if(leaf.Length==0 || leaf.IndexOf(':')>=0) throw new IOException("Invalid managed filename.");
            Pin(parent);
            SafeFileHandle root;
            if(!handles.TryGetValue(parent,out root)) throw new DirectoryNotFoundException(parent);
            IntPtr text=Marshal.StringToHGlobalUni(leaf),name=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(UnicodeString)));
            try {
                Marshal.StructureToPtr(new UnicodeString {Length=(ushort)(leaf.Length*2),Maximum=(ushort)(leaf.Length*2+2),Buffer=text},name,false);
                ObjectAttributes attributes=new ObjectAttributes {Length=Marshal.SizeOf(typeof(ObjectAttributes)),Root=root.DangerousGetHandle(),Name=name,Attributes=0x40,Security=security};
                SafeFileHandle file;IoStatus result;
                int status=NtCreateFile(out file,access|0x100080,ref attributes,out result,IntPtr.Zero,0, directory?3u:1u,disposition,0x200020u|(directory?1u:0x40u),IntPtr.Zero,0);
                if(status<0) {if(file!=null) file.Dispose();throw new IOException("Cannot open managed path: "+path,new Win32Exception((int)RtlNtStatusToDosError(status)));}
                FileInfo info;
                if(!GetFileInformationByHandle(file,out info) || (info.Attributes&0x400)!=0) {file.Dispose();throw new IOException("Reparse points are not allowed in managed paths: "+path);}
                return file;
            } finally {Marshal.FreeHGlobal(name);Marshal.FreeHGlobal(text);}
        }

        public FileStream Read(string path) {return new FileStream(Relative(path,0x80000000,1,false),FileAccess.Read);}
        public FileStream WriteNew(string path) {return new FileStream(Relative(path,0x40000000,2,false),FileAccess.Write);}
        public string ReadText(string path) {using(FileStream file=Read(path)) using(StreamReader reader=new StreamReader(file,System.Text.Encoding.UTF8,true)) return reader.ReadToEnd();}
        public string Hash(string path) {using(FileStream file=Read(path)) using(System.Security.Cryptography.SHA256 hash=System.Security.Cryptography.SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant();}
        public void Copy(string source,string destination) {using(FileStream input=Read(source)) using(FileStream output=WriteNew(destination)) {input.CopyTo(output);output.Flush(true);}}
        public void CreateDirectory(string path) {
            string full=Path.GetFullPath(path);
            using(SafeFileHandle file=Relative(full,0x80000000,2,true)) { }
            Pin(full);
        }
        public void CreatePrivateTree(string path)
        {
            IntPtr descriptor;uint size;
            if(!ConvertStringSecurityDescriptorToSecurityDescriptor("O:BAG:BAD:P(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)",1,out descriptor,out size)) throw new Win32Exception();
            try {
                using(SafeFileHandle file=Relative(path,0x80080000,2,true,descriptor)) {
                    IntPtr label;uint labelSize;
                    if(!ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;OICI;NW;;;HI)",1,out label,out labelSize)) throw new Win32Exception();
                    try {
                        bool present,defaulted;IntPtr sacl;
                        if(!GetSecurityDescriptorSacl(label,out present,out sacl,out defaulted) || !present) throw new Win32Exception();
                        uint error=SetSecurityInfo(file,1,0x10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,sacl);
                        if(error!=0) throw new Win32Exception((int)error);
                    } finally {LocalFree(label);}
                    Pin(path);
                }
            } finally {LocalFree(descriptor);}
            VerifyPrivateTree(path);
        }

        public void VerifyPrivateTree(string path)
        {
            Pin(path);
            using(SafeFileHandle file=Relative(path,0x20000,1,true)) {
                uint size;GetKernelObjectSecurity(file,0x15,null,0,out size);
                if(size==0) throw new Win32Exception();
                byte[] bytes=new byte[size];
                if(!GetKernelObjectSecurity(file,0x15,bytes,size,out size)) throw new Win32Exception();
                var descriptor=new System.Security.AccessControl.RawSecurityDescriptor(bytes,0);
                bool owner=descriptor.Owner!=null && (descriptor.Owner.Value=="S-1-5-32-544" || descriptor.Owner.Value=="S-1-5-18");
                bool dacl=(descriptor.ControlFlags & System.Security.AccessControl.ControlFlags.DiscretionaryAclProtected)!=0 && descriptor.DiscretionaryAcl!=null && descriptor.DiscretionaryAcl.Count==2;
                bool admin=false,system=false,label=false;
                if(dacl) foreach(System.Security.AccessControl.GenericAce ace in descriptor.DiscretionaryAcl) {
                    var allowed=ace as System.Security.AccessControl.CommonAce;
                    if(allowed==null || allowed.AceQualifier!=System.Security.AccessControl.AceQualifier.AccessAllowed || allowed.AccessMask!=0x1f01ff || (int)allowed.AceFlags!=3) {dacl=false;break;}
                    if(allowed.SecurityIdentifier.Value=="S-1-5-32-544") admin=true;
                    else if(allowed.SecurityIdentifier.Value=="S-1-5-18") system=true;
                    else dacl=false;
                }
                if(descriptor.SystemAcl!=null) foreach(System.Security.AccessControl.GenericAce ace in descriptor.SystemAcl) {
                    byte[] raw=new byte[ace.BinaryLength];ace.GetBinaryForm(raw,0);
                    if(raw[0]==0x11 && (raw[1]&3)==3 && (BitConverter.ToInt32(raw,4)&1)!=0 && new System.Security.Principal.SecurityIdentifier(raw,8).Value=="S-1-16-12288") label=true;
                }
                if(!owner || !dacl || !admin || !system || !label) throw new IOException("Installation backup permissions are not trusted.");
            }
        }

        public void Delete(string path) {
            using(SafeFileHandle file=Relative(path,0x10000,1,false)) {
                IntPtr data=Marshal.AllocHGlobal(1);
                try {Marshal.WriteByte(data,1);IoStatus result;int status=NtSetInformationFile(file,out result,data,1,13);
                    if(status<0) throw new IOException("Cannot remove managed file.",new Win32Exception((int)RtlNtStatusToDosError(status)));
                } finally {Marshal.FreeHGlobal(data);}
            }
        }

        public void Replace(string source,string destination)
        {
            Pin(Path.GetDirectoryName(source));Pin(Path.GetDirectoryName(destination));
            using(SafeFileHandle file=Relative(source,0x70000,1,false)) {
                if(file.IsInvalid) throw new Win32Exception();
                FileInfo info;
                if(!GetFileInformationByHandle(file,out info) || (info.Attributes&0x410)!=0) throw new IOException("Invalid replacement file.");
                PreserveDestinationDacl(file,destination);
                byte[] name=System.Text.Encoding.Unicode.GetBytes(Path.GetFileName(destination));
                int rootOffset=IntPtr.Size==8?8:4,lengthOffset=rootOffset+IntPtr.Size,nameOffset=lengthOffset+4;
                IntPtr buffer=Marshal.AllocHGlobal(nameOffset+name.Length);
                try {
                    for(int i=0;i<nameOffset;i++) Marshal.WriteByte(buffer,i,0);
                    Marshal.WriteByte(buffer,0,1);
                    Marshal.WriteIntPtr(buffer,rootOffset,handles[Path.GetDirectoryName(Path.GetFullPath(destination))].DangerousGetHandle());
                    Marshal.WriteInt32(buffer,lengthOffset,name.Length);Marshal.Copy(name,0,IntPtr.Add(buffer,nameOffset),name.Length);
                    IoStatus result;int status=NtSetInformationFile(file,out result,buffer,(uint)(nameOffset+name.Length),10);
                    if(status<0) throw new IOException("Atomic installation replace failed.",new Win32Exception((int)RtlNtStatusToDosError(status)));
                } finally {Marshal.FreeHGlobal(buffer);}
            }
        }

        private void PreserveDestinationDacl(SafeFileHandle source,string destination)
        {
            SafeFileHandle target;
            try {target=Relative(destination,0x20000,1,false);}
            catch(IOException error) {
                Win32Exception native=error.InnerException as Win32Exception;
                if(native!=null && native.NativeErrorCode==2) return;
                throw;
            }
            using(target) {
                uint size;GetKernelObjectSecurity(target,4,null,0,out size);
                if(size==0) throw new Win32Exception();
                byte[] descriptor=new byte[size];
                if(!GetKernelObjectSecurity(target,4,descriptor,size,out size)) throw new Win32Exception();
                ushort control;uint revision;
                if(!GetSecurityDescriptorControl(descriptor,out control,out revision)) throw new Win32Exception();
                GCHandle pin=GCHandle.Alloc(descriptor,GCHandleType.Pinned);
                try {
                    bool present,defaulted;IntPtr dacl;
                    if(!GetSecurityDescriptorDacl(pin.AddrOfPinnedObject(),out present,out dacl,out defaulted) || !present) throw new IOException("Missing destination DACL.");
                    uint error=SetSecurityInfo(source,1,4u|((control&0x1000)!=0?0x80000000u:0x20000000u),IntPtr.Zero,IntPtr.Zero,dacl,IntPtr.Zero);
                    if(error!=0) throw new Win32Exception((int)error);
                } finally {pin.Free();}
            }
        }

        public static void SetHighIntegrity(string path)
        {
            IntPtr descriptor;uint size;
            if(!ConvertStringSecurityDescriptorToSecurityDescriptor("S:(ML;OICI;NW;;;HI)",1,out descriptor,out size)) throw new Win32Exception();
            try {
                bool present,defaulted;IntPtr sacl;
                if(!GetSecurityDescriptorSacl(descriptor,out present,out sacl,out defaulted) || !present) throw new Win32Exception();
                uint error=SetNamedSecurityInfo(path,1,0x10,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,sacl);
                if(error!=0) throw new Win32Exception((int)error);
            } finally {LocalFree(descriptor);}
        }

        public void Pin(string path)
        {
            string full=Path.GetFullPath(path), drive=Path.GetPathRoot(full);
            if(full.StartsWith(@"\\",StringComparison.Ordinal)) throw new IOException("Network paths are not supported.");
            string cursor=drive;
            Open(cursor,true);
            foreach(string part in full.Substring(drive.Length).Split(new[] {Path.DirectorySeparatorChar},StringSplitOptions.RemoveEmptyEntries)) {
                cursor=Path.Combine(cursor,part);
                if(!Open(cursor,false)) break;
            }
        }

        private bool Open(string path,bool volumeRoot)
        {
            if(handles.ContainsKey(path)) {
                FileInfo existing;
                if(!GetFileInformationByHandle(handles[path],out existing) || (existing.Attributes&0x400)!=0) throw new IOException("Managed directory changed to a reparse point.");
                return true;
            }
            SafeFileHandle handle;
            try {
                handle=volumeRoot ? CreateFile(path,0x80000000,3,IntPtr.Zero,3,0x02200000,IntPtr.Zero) : Relative(path,0x80000000,1,true);
            } catch(IOException error) {
                Win32Exception win=error.InnerException as Win32Exception;
                if(win!=null && (win.NativeErrorCode==2 || win.NativeErrorCode==3 || win.NativeErrorCode==267)) return false;
                throw;
            }
            if(handle.IsInvalid) {int error=Marshal.GetLastWin32Error();handle.Dispose();throw new Win32Exception(error);}
            FileInfo info;
            if(!GetFileInformationByHandle(handle,out info)) {int error=Marshal.GetLastWin32Error();handle.Dispose();throw new Win32Exception(error);}
            if((info.Attributes&0x400)!=0) {handle.Dispose();throw new IOException("Reparse points are not allowed in managed paths: "+path);}
            if((info.Attributes&0x10)==0) {handle.Dispose();return false;}
            handles.Add(path,handle);order.Add(path);return true;
        }

        public void Release(string path)
        {
            string full=Path.GetFullPath(path);SafeFileHandle handle;
            if(handles.TryGetValue(full,out handle)) {handles.Remove(full);order.Remove(full);handle.Dispose();}
        }

        public void Dispose()
        {
            for(int i=order.Count-1;i>=0;i--) handles[order[i]].Dispose();
            order.Clear();handles.Clear();
        }
    }
}
