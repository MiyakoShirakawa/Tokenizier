using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Bridge.SfaPatch;

internal static class InstallerSecurityTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SidAndAttributes {internal IntPtr Sid;internal uint Attributes;}
    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool OpenProcessToken(IntPtr process,uint access,out IntPtr token);
    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool CreateRestrictedToken(IntPtr token,uint flags,uint count,[In] SidAndAttributes[] disabled,uint privileges,IntPtr deleted,uint restricted,IntPtr sids,out IntPtr result);
    [DllImport("advapi32.dll",SetLastError=true)]
    private static extern bool SetTokenInformation(IntPtr token,int information,ref SidAndAttributes value,int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    private static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    private static extern bool DeviceIoControl(SafeFileHandle handle,uint code,byte[] input,int size,IntPtr output,int outputSize,out int returned,IntPtr overlapped);
    private static bool SetJunction(SafeFileHandle handle,string target)
    {
        byte[] path=System.Text.Encoding.Unicode.GetBytes(@"\??\"+target),buffer=new byte[20+path.Length];
        Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,buffer,0,4);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(buffer.Length-8)),0,buffer,4,2);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)path.Length),0,buffer,10,2);
        Buffer.BlockCopy(BitConverter.GetBytes((ushort)(path.Length+2)),0,buffer,12,2);
        Buffer.BlockCopy(path,0,buffer,16,path.Length);int returned;
        bool result=DeviceIoControl(handle,0x900A4,buffer,buffer.Length,IntPtr.Zero,0,out returned,IntPtr.Zero);
        return result;
    }
    private static int count;
    private static void Check(bool value,string name) {if(!value) throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    private static bool Denied(Action action)
    {try {action();return false;} catch(UnauthorizedAccessException) {return true;} catch(IOException) {return true;}}

    private static void Restricted(Action action)
    {
        IntPtr token=IntPtr.Zero,restricted=IntPtr.Zero,sid=IntPtr.Zero;
        try {
            if(!OpenProcessToken(Process.GetCurrentProcess().Handle,0x8A,out token)) throw new Win32Exception();
            SecurityIdentifier admin=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);
            byte[] data=new byte[admin.BinaryLength];admin.GetBinaryForm(data,0);
            sid=Marshal.AllocHGlobal(data.Length);Marshal.Copy(data,0,sid,data.Length);
            if(!CreateRestrictedToken(token,1,1,new[] {new SidAndAttributes {Sid=sid}},0,IntPtr.Zero,0,IntPtr.Zero,out restricted)) throw new Win32Exception();
            SecurityIdentifier medium=new SecurityIdentifier("S-1-16-8192");
            byte[] integrity=new byte[medium.BinaryLength];medium.GetBinaryForm(integrity,0);
            Marshal.FreeHGlobal(sid);sid=Marshal.AllocHGlobal(integrity.Length);Marshal.Copy(integrity,0,sid,integrity.Length);
            SidAndAttributes label=new SidAndAttributes {Sid=sid,Attributes=0x20};
            if(!SetTokenInformation(restricted,25,ref label,Marshal.SizeOf(typeof(SidAndAttributes))+integrity.Length)) throw new Win32Exception();
            string user=WindowsIdentity.GetCurrent().User.Value;
            using(WindowsImpersonationContext context=WindowsIdentity.Impersonate(restricted)) {
                Check(WindowsIdentity.GetCurrent().User.Value==user && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator),
                    "attacker token retains same user with Administrators disabled");
                action();
            }
        }
        finally {if(sid!=IntPtr.Zero) Marshal.FreeHGlobal(sid);if(restricted!=IntPtr.Zero) CloseHandle(restricted);if(token!=IntPtr.Zero) CloseHandle(token);}
    }

    internal static int Run(string root)
    {
        count=0;
        string control=Path.Combine(root,"same-user-control");
        DirectorySecurity legacy=new DirectorySecurity();legacy.SetAccessRuleProtection(true,false);legacy.SetOwner(WindowsIdentity.GetCurrent().User);
        legacy.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        Directory.CreateDirectory(control,legacy);string originalPayload=Path.Combine(control,"payload.dll");File.WriteAllText(originalPayload,"original");
        Restricted(delegate {File.WriteAllText(originalPayload,"replaced");Check(File.ReadAllText(originalPayload)=="replaced","old user-owned workspace permits the same-user replacement attack");});
        Check(File.ReadAllText(originalPayload)=="replaced","original vulnerable workspace attack is observable");
        using(PackageWorkspace workspace=new PackageWorkspace()) {
            string generated=Path.Combine(workspace.Root,"generated");Directory.CreateDirectory(generated);
            string file=Path.Combine(generated,"payload.dll");File.WriteAllText(file,"trusted synthetic payload");
            FileSecurity descriptor=File.GetAccessControl(file);
            descriptor.SetOwner(WindowsIdentity.GetCurrent().User);File.SetAccessControl(file,descriptor);
            Restricted(delegate {
                Check(Denied(delegate {File.WriteAllText(file,"replacement");}),"same-user restricted token cannot replace generated payload");
                Check(Denied(delegate {File.WriteAllText(Path.Combine(generated,"package.json"),"replacement");}),"same-user restricted token cannot forge generated manifest");
                Check(Denied(delegate {Directory.Move(generated,generated+"-moved");}),"same-user restricted token cannot redirect generated directory");
                Check(Denied(delegate {FileSecurity change=new FileSecurity();change.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));File.SetAccessControl(file,change);}),
                    "generated file owner cannot regain write access through WRITE_DAC");
                Check(Denied(delegate {DirectorySecurity change=new DirectorySecurity();change.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));Directory.SetAccessControl(workspace.Root,change);}),
                    "same-user restricted token cannot rewrite private workspace DACL");
            });
            Check(File.ReadAllText(file)=="trusted synthetic payload","blocked attacks preserve generated bytes");
            File.WriteAllText(file,"legitimate update");Check(File.ReadAllText(file)=="legitimate update","elevated producer can write generated payload normally");
        }
        string privateBackup=Path.Combine(root,"private-backup"),untrustedBackup=Path.Combine(root,"untrusted-backup");
        Directory.CreateDirectory(untrustedBackup);
        using(PathGuard guard=new PathGuard()) {
            Check(Denied(delegate {guard.VerifyPrivateTree(untrustedBackup);}),"precreated writable rollback directory is rejected");
            guard.CreatePrivateTree(privateBackup);guard.VerifyPrivateTree(privateBackup);
            Check(true,"fresh handle-relative private backup passes trust validation");
            string payload=Path.Combine(privateBackup,"payload");guard.CreateDirectory(payload);
            string state=Path.Combine(privateBackup,"state.json"),manifest=Path.Combine(payload,"package.json");
            File.WriteAllText(state,"trusted journal");File.WriteAllText(manifest,"trusted manifest");
            FileSecurity owner=File.GetAccessControl(manifest);owner.SetOwner(WindowsIdentity.GetCurrent().User);File.SetAccessControl(manifest,owner);
            Restricted(delegate {
                Check(Denied(delegate {File.WriteAllText(state,"forged");}),"same-user medium token cannot forge persistent rollback journal");
                Check(Denied(delegate {File.WriteAllText(manifest,"forged");}),"same-user medium token cannot forge persistent rollback manifest");
                Check(Denied(delegate {FileSecurity acl=new FileSecurity();acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));File.SetAccessControl(manifest,acl);}),"inherited high label blocks rollback child-owner DACL takeover");
            });
        }
        using(PathGuard guard=new PathGuard()) {
            guard.VerifyPrivateTree(privateBackup);
            Check(guard.ReadText(Path.Combine(privateBackup,"state.json"))=="trusted journal","private rollback directory remains trusted across installer sessions");
        }
        string parent=Path.Combine(root,"directory-race"),leaf=Path.Combine(parent,"Release");Directory.CreateDirectory(leaf);
        using(PathGuard guard=new PathGuard()) {
            guard.Pin(leaf);
            Check(Denied(delegate {Directory.Move(leaf,leaf+"-moved");}),"directory lease blocks Release rename after validation");
            Check(Denied(delegate {Directory.Move(parent,parent+"-moved");}),"directory lease blocks ancestor rename after validation");
            using(SafeFileHandle writer=CreateFile(leaf,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                Check(!writer.IsInvalid && SetJunction(writer,parent),"in-place junction attack control succeeds on writable directory");
                try {Check(Denied(delegate {using(FileStream file=guard.WriteNew(Path.Combine(leaf,"escaped"))) {file.WriteByte(1);}}),"changed directory reparse point fails closed before mutation");}
                finally {byte[] clear=new byte[8];Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,clear,0,4);int returned;
                    if(!DeviceIoControl(writer,0x900AC,clear,8,IntPtr.Zero,0,out returned,IntPtr.Zero)) throw new Win32Exception();}
                Check(!File.Exists(Path.Combine(parent,"escaped")),"junction target remains untouched");
            }
            string item=Path.Combine(leaf,"item");File.WriteAllText(item,"first");
            FileSecurity permissions=File.GetAccessControl(item);permissions.SetAccessRuleProtection(true,true);
            File.SetAccessControl(item,permissions);
            string expectedPermissions=File.GetAccessControl(item).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
            string replacement=Path.Combine(leaf,"replacement");File.WriteAllText(replacement,"second");
            guard.Replace(replacement,item);Check(File.ReadAllText(item)=="second","directory leases preserve ordinary atomic file replacement");
            Check(File.GetAccessControl(item).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==expectedPermissions,"atomic replacement preserves the destination protected DACL");
            File.Delete(item);Check(!File.Exists(item),"directory leases preserve ordinary file removal");
        }
        using(SafeFileHandle writer=CreateFile(leaf,0x10000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
            Check(!writer.IsInvalid,"preopened directory delete handle control succeeds");
            using(PathGuard guard=new PathGuard()) Check(Denied(delegate {guard.Pin(leaf);}),"preexisting attacker delete handle causes lease acquisition to fail closed");
        }
        string outside=Path.Combine(root,"junction-outside"),canary=Path.Combine(outside,"canary");Directory.CreateDirectory(outside);File.WriteAllText(canary,"unchanged");
        string sourceFile=Path.Combine(parent,"input");File.WriteAllText(sourceFile,"trusted");
        using(PathGuard guard=new PathGuard()) {
            guard.Pin(leaf);bool stop=false;Exception attackFailure=null;int swaps=0;
            System.Threading.Thread attack=new System.Threading.Thread(delegate() {
                try {
                    using(SafeFileHandle writer=CreateFile(leaf,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                        if(writer.IsInvalid) throw new Win32Exception();
                        while(!System.Threading.Volatile.Read(ref stop)) {
                            if(SetJunction(writer,outside)) {
                                System.Threading.Interlocked.Increment(ref swaps);
                                byte[] clear=new byte[8];Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,clear,0,4);int returned;
                                if(!DeviceIoControl(writer,0x900AC,clear,8,IntPtr.Zero,0,out returned,IntPtr.Zero)) throw new Win32Exception();
                            }
                        }
                    }
                } catch(Exception error) {attackFailure=error;}
            });
            attack.Start();
            try {
                for(int i=0;i<80;i++) {
                    string temporary=Path.Combine(leaf,"raced-"+i),target=Path.Combine(leaf,"target-"+i);
                    try {guard.Copy(sourceFile,temporary);guard.Replace(temporary,target);guard.Hash(target);guard.Delete(target);} catch(IOException) { }
                }
            } finally {System.Threading.Volatile.Write(ref stop,true);attack.Join();}
            if(attackFailure!=null) throw attackFailure;
            Check(swaps>0,"junction racer actually overlaps managed file operations");
            Check(Directory.GetFileSystemEntries(outside).Length==1 && File.ReadAllText(canary)=="unchanged","raced copy replace hash and delete never modify junction destination");
        }
        Directory.Move(leaf,leaf+"-moved");Check(Directory.Exists(leaf+"-moved"),"completed transaction releases directory leases");

        string wbAclHost=Path.Combine(root,"wb-acl-host");
        string wbCompanyDir=Path.Combine(wbAclHost,"BridgeMobility");
        string wbAclRoot=Path.Combine(wbCompanyDir,"IstaWorkbench");
        Directory.CreateDirectory(wbAclHost);
        Bridge.IstaManualAuth.WorkbenchStorage.OverrideRootForTest=wbAclRoot;
        Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest=true;
        try {
            Restricted(delegate {
                Directory.CreateDirectory(wbCompanyDir);
            });
            Check(Directory.Exists(wbCompanyDir),"attacker precreation of parent BridgeMobility succeeds under unhardened host");
            Bridge.IstaManualAuth.WorkbenchStorage.EnsureSharedProtectedRootForAdminWrite();
            string sampleSettings="{\"language\":\"zh-CN\",\"timeoutSeconds\":600}";
            Bridge.IstaManualAuth.WorkbenchStorage.WriteProtectedFileAtomic(
                Bridge.IstaManualAuth.WorkbenchStorage.WorkbenchRoot,
                Bridge.IstaManualAuth.WorkbenchStorage.SettingsPath,
                System.Text.Encoding.UTF8.GetBytes(sampleSettings));
            string bagSeed=Path.Combine(root,"wb-acl-bag-seed.json");
            File.WriteAllText(bagSeed,"{\"VIN17\":\"WBA12345678901234\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x001A\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"1\",\"TokenRaw\":\"0xAA\",\"SigningCert\":\"0xBB\"}]}");
            Bridge.IstaManualAuth.VehicleBagImportResult bagImp=Bridge.IstaManualAuth.VehicleBagStore.ImportFiles(new[] {bagSeed},"WBA12345678901234");
            Check(bagImp.Ok,"WorkbenchStorage protected root accepts elevated bag import");
            int testPid=987654;
            string statusPath=Bridge.IstaManualAuth.WorkbenchRuntimeStatus.GetStatusFilePath(testPid);
            Restricted(delegate {
                Check(File.ReadAllText(Bridge.IstaManualAuth.WorkbenchStorage.SettingsPath)==sampleSettings,
                    "restricted medium user can read shared WorkbenchStorage settings");
                string[] bagFiles=Bridge.IstaManualAuth.VehicleBagStore.ListBagFiles("WBA12345678901234");
                Check(bagFiles.Length==1 && File.ReadAllText(bagFiles[0]).Contains("WBA12345678901234"),
                    "restricted medium user can read shared VehicleBag files");
                Check(Denied(delegate {Directory.Move(wbAclRoot,wbAclRoot+"-renamed");}),
                    "restricted medium user cannot rename WorkbenchRoot despite precreating parent directory");
                Check(Denied(delegate {File.WriteAllText(Bridge.IstaManualAuth.WorkbenchStorage.SettingsPath,"tampered");}),
                    "restricted medium user cannot tamper shared settings");
                Check(Denied(delegate {File.WriteAllText(bagFiles[0],"tampered");}),
                    "restricted medium user cannot tamper shared VehicleBag files");
                Check(Denied(delegate {
                    DirectorySecurity acl=new DirectorySecurity();
                    acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));
                    Directory.SetAccessControl(Bridge.IstaManualAuth.WorkbenchStorage.WorkbenchRoot,acl);
                }),"restricted medium user cannot rewrite WorkbenchRoot DACL");
                File.WriteAllText(statusPath,"{\"pid\":987654,\"vin\":\"WBA12345678901234\",\"autoFeedCount\":1,\"lastKind\":\"Sec4Diag\"}");
                Check(File.Exists(statusPath),"restricted medium user can write runtime status under Status directory");
                Check(Denied(delegate {
                    DirectorySecurity acl=new DirectorySecurity();
                    acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));
                    Directory.SetAccessControl(Bridge.IstaManualAuth.WorkbenchStorage.RuntimeStatusRoot,acl);
                }),"restricted medium user cannot rewrite Status DACL");
                string reqMetaPath=Path.Combine(Bridge.IstaManualAuth.WorkbenchStorage.RecentRequestsRoot,"med.meta.json");
                File.WriteAllText(reqMetaPath,"{}");
                Check(File.Exists(reqMetaPath),"restricted medium user can write recent requests under RecentRequests directory");
                Check(Denied(delegate {
                    DirectorySecurity acl=new DirectorySecurity();
                    acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));
                    Directory.SetAccessControl(Bridge.IstaManualAuth.WorkbenchStorage.RecentRequestsRoot,acl);
                }),"restricted medium user cannot rewrite RecentRequests DACL");
            });
            Check(File.ReadAllText(Bridge.IstaManualAuth.WorkbenchStorage.SettingsPath)==sampleSettings,
                "blocked attacks leave shared settings intact");
            Bridge.IstaManualAuth.WorkbenchRuntimeStatus.CleanupForProcess(testPid);
            Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest=false;
            string juncTarget=Path.Combine(root,"wb-junction-target");
            Directory.CreateDirectory(juncTarget);
            string juncCanary=Path.Combine(juncTarget,"canary.txt");
            File.WriteAllText(juncCanary,"keep");
            string userBagVinDir=Path.Combine(Bridge.IstaManualAuth.WorkbenchStorage.UserVehicleBagsRoot,"WBAJUNC0000000001");
            Directory.CreateDirectory(userBagVinDir);
            using(SafeFileHandle uHandle=CreateFile(userBagVinDir,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                Check(!uHandle.IsInvalid && SetJunction(uHandle,juncTarget),"test creates junction in UserVehicleBagsRoot");
            }
            Bridge.IstaManualAuth.VehicleBagStore.ClearBag("WBAJUNC0000000001");
            Check(File.Exists(juncCanary) && File.ReadAllText(juncCanary)=="keep",
                "ClearBag refuses UserVehicleBagsRoot junction without deleting target files");
            using(SafeFileHandle uHandle=CreateFile(userBagVinDir,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                if(!uHandle.IsInvalid) {
                    byte[] clear=new byte[8];Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,clear,0,4);int returned;
                    DeviceIoControl(uHandle,0x900AC,clear,8,IntPtr.Zero,0,out returned,IntPtr.Zero);
                }
            }
            string reqSubDir=Path.Combine(Bridge.IstaManualAuth.WorkbenchStorage.RecentRequestsRoot,"sub-junc");
            Directory.CreateDirectory(reqSubDir);
            using(SafeFileHandle rHandle=CreateFile(reqSubDir,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                Check(!rHandle.IsInvalid && SetJunction(rHandle,juncTarget),"test creates junction in RecentRequestsRoot");
            }
            Bridge.IstaManualAuth.RequestHistoryStore.ClearAll();
            Check(File.Exists(juncCanary) && File.ReadAllText(juncCanary)=="keep",
                "RequestHistoryStore.ClearAll refuses RecentRequests junction without deleting target files");
            using(SafeFileHandle rHandle=CreateFile(reqSubDir,0x40000000,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)) {
                if(!rHandle.IsInvalid) {
                    byte[] clear=new byte[8];Buffer.BlockCopy(BitConverter.GetBytes(0xA0000003u),0,clear,0,4);int returned;
                    DeviceIoControl(rHandle,0x900AC,clear,8,IntPtr.Zero,0,out returned,IntPtr.Zero);
                }
            }
        }
        finally {
            Bridge.IstaManualAuth.WorkbenchStorage.EnforceAclsInTest=false;
            Bridge.IstaManualAuth.WorkbenchStorage.OverrideRootForTest=null;
        }
        return count;
    }
}
