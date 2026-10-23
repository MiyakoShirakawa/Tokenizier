using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using System.Threading;
using Bridge.IstaManualAuth;
using Microsoft.Web.WebView2.Wpf;

internal static class UiSmoke
{
    private static string root;
    private static Exception failure;
    private static IEnumerable<DependencyObject> Children(DependencyObject item)
    {
        yield return item;
        foreach (object child in LogicalTreeHelper.GetChildren(item)) {
            DependencyObject dependency = child as DependencyObject;
            if (dependency != null) foreach (DependencyObject nested in Children(dependency)) yield return nested;
        }
    }
    private static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    private static void Click(AuthWindow window, string label)
    {
        Button button=Children(window).OfType<Button>().Single(b=>Convert.ToString(b.Content)==label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static AuthRequest Request(bool large)
    {
        string text="{\"vin17\":\"TEST0000000000000\",\"publicKey\":\"AA==\",\"certReqProfile\":\"crp_subCA_4ISTA\",\"request\":\""+(large?new String('X',8000):"synthetic UI check")+"\"}";
        return AuthRequest.Create("Sec4Diag",text,Encoding.UTF8.GetBytes(text),"TEST0000000000000","request.json");
    }
    private static async System.Threading.Tasks.Task CaptureWindow(AuthWindow window,WebView2 web,string name)
    {
                    window.UpdateLayout();
                    RenderTargetBitmap bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    bitmap.Render(window);
                    PngBitmapEncoder encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using(FileStream file=File.Create(Path.Combine(root,name+"-native.png"))) encoder.Save(file);
                    using(FileStream file=File.Create(Path.Combine(root,name+"-web.png")))
                        await web.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,file);
                    BitmapImage webImage=new BitmapImage();
                    webImage.BeginInit();webImage.CacheOption=BitmapCacheOption.OnLoad;
                    webImage.UriSource=new Uri(Path.Combine(root,name+"-web.png"));webImage.EndInit();webImage.Freeze();
                    System.Windows.Media.DrawingVisual combined=new System.Windows.Media.DrawingVisual();
                    using(System.Windows.Media.DrawingContext drawing=combined.RenderOpen()) {
                        drawing.DrawImage(bitmap,new Rect(0,0,window.ActualWidth,window.ActualHeight));
                        System.Windows.Point origin=web.TransformToAncestor(window).Transform(new System.Windows.Point(0,0));
                        drawing.DrawImage(webImage,new Rect(origin.X,origin.Y,web.ActualWidth,web.ActualHeight));
                    }
                    RenderTargetBitmap preview=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    preview.Render(combined);
                    PngBitmapEncoder previewEncoder=new PngBitmapEncoder();previewEncoder.Frames.Add(BitmapFrame.Create(preview));
                    using(FileStream file=File.Create(Path.Combine(root,name+".png"))) previewEncoder.Save(file);
                    }

    private static void RunWindow(bool save, bool large, bool screenshot)
    {
        AuthRequest request=Request(large);
        AuthWindow window=new AuthWindow(request,new CaptureStore(Path.Combine(root,"sessions")),delegate(string text) {return new PreparedReply {CertificateResponse=ReplyAdapter.ParseSec4Diag(request,text,"CaSubCa")};});
        window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        window.ShowInTaskbar=true;
        window.Topmost=true;
        if(large) {window.Width=window.MinWidth;window.Height=window.MinHeight;}
        DateTime limit=DateTime.UtcNow.AddSeconds(20);
        DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
        timer.Tick+=async delegate {
            try {
                WebView2 web=Children(window).OfType<WebView2>().FirstOrDefault();
                if (web==null || web.CoreWebView2==null || web.CoreWebView2.Source!="about:blank") {
                    if (DateTime.UtcNow<limit) return;
                    throw new Exception("WebView2 failed to display local content");
                }
                timer.Stop();
                await System.Threading.Tasks.Task.Delay(1000);
                string page=await web.CoreWebView2.ExecuteScriptAsync(large
                    ? "document.body.innerText"
                    : "document.images.length===1 && document.images[0].complete && document.images[0].naturalWidth>0");
                Assert(large ? page.Contains("请求内容较大，请导出请求。") : page=="true",large?"oversize QR directs full request export":"complete QR image renders in local page");
                Assert(!web.CoreWebView2.Settings.IsScriptEnabled && !web.CoreWebView2.Settings.IsWebMessageEnabled && !web.CoreWebView2.Settings.AreHostObjectsAllowed,"local WebView disables scripts and host bridge");
                Button saveButton=Children(window).OfType<Button>().Single(b=>Convert.ToString(b.Content)=="提交验证");
                TextBox reply=Children(window).OfType<TextBox>().Single();
                Assert(window.Title=="SFA 安全令牌认证","window title matches SFA workflow");
                Assert(Children(window).OfType<Image>().Count()==3,"three vector brand logos are visible");
                TextBlock waiting=Children(window).OfType<TextBlock>().Single(t=>t.Text=="等待回复");
                Assert(waiting.FontWeight==FontWeights.Bold,"waiting status uses bold type");
                Assert(reply.ActualWidth>240 && reply.ActualHeight>=220 && web.ActualWidth>240 && web.ActualHeight>=210,"request and reply remain usable at dialog size");
                Assert(!saveButton.IsEnabled,"blank reply cannot submit");
                if(screenshot) await CaptureWindow(window,web,"waiting");
                reply.Text=" \r\n "; Assert(!saveButton.IsEnabled,"whitespace reply cannot submit");
                reply.Text="  示例 +/=\r\n完整回复  ";
                Assert(saveButton.IsEnabled,"manual reply enables save");
                Click(window,"提交验证");
                Assert(window.IsVisible && window.Outcome.Action==CaptureAction.Cancelled && !Directory.Exists(Path.Combine(root,"sessions",request.RequestId)),"invalid reply stays open without persistence or delivery");
                Assert(waiting.Foreground==AuthStatus.Error && waiting.FontWeight==FontWeights.Bold,"format failure status is bold red");
                if(screenshot) await CaptureWindow(window,web,"invalid-reply");
                reply.Text=" {\"vin17\":\"TEST0000000000000\",\"certificate\":\"AA==\",\"certificateChain\":[\"AQ==\"]} \r\n";
                bool copied=false;
                for(int attempt=0;attempt<20 && !copied;attempt++) {
                    Click(window,"复制请求");
                    try {copied=Clipboard.GetText()==request.Payload;}
                    catch(System.Runtime.InteropServices.ExternalException) { }
                    if(!copied) await System.Threading.Tasks.Task.Delay(100);
                }
                Assert(copied,"copy exports complete request text");
                if(screenshot) await CaptureWindow(window,web,"popup");
                if(save) {
                    string expected=reply.Text;
                    Click(window,"提交验证");
                    Assert(window.Outcome.Action==CaptureAction.Saved,"save closes dialog with saved state");
                    Assert(window.Outcome.Reply!=null && window.Outcome.Reply.CertificateResponse!=null,"saved outcome contains prepared native DTO");
                    string session=window.Outcome.SessionDirectory;
                    byte[] entropy;
                    using(SHA256 sha=SHA256.Create()) entropy=sha.ComputeHash(Encoding.UTF8.GetBytes("Bridge.IstaManualAuth.Reply.v3\n"+request.RequestId+"\n"+request.RequestSha256));
                    string actual=Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(session,"reply.dpapi")),entropy,DataProtectionScope.CurrentUser));
                    Assert(actual==expected,"UI reply reaches encrypted store intact");
                } else {
                    Click(window,"取消");
                    Assert(window.Outcome.Action==CaptureAction.Cancelled,"cancel closes without authorizing");
                    Assert(!Directory.Exists(Path.Combine(root,"sessions",request.RequestId)),"cancel does not create a reply session");
                }
            } catch(Exception error) {timer.Stop();failure=error;window.Close();}
        };
        window.Loaded+=delegate {timer.Start();};
        window.ShowDialog();
        timer.Stop();
        if(failure!=null) throw failure;
    }
    [STAThread]
    private static int Main()
    {
        root=Path.Combine(Path.GetTempPath(),"IstaManualAuthUI-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            Application app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
            RunWindow(true,false,true);
            RunWindow(false,true,false);
            RunTokenManualHandoff(false);
            RunTokenManualHandoff(true);
            RunSfaPackageWindow(false);
            RunSfaPackageWindow(true);
            RunSfaPackageWindow(false, true);
            RunSfaPackageWindow(true, true);
            RunCancelledWindow(false);
            RunCancelledWindow(true);
            Assert(AuthWindow.ReplyTimeout == TimeSpan.FromSeconds(300), "reply deadline is 300 seconds");
            RunDeadlineWindow(0);
            RunDeadlineWindow(1);
            RunDeadlineWindow(2);
            RunResultWindow(true, false, false);
            RunResultWindow(false, false, false);
            RunResultWindow(true, true, false);
            RunResultWindow(false, true, false);
            RunResultWindow(false, true, true);
            app.Shutdown();
            Console.WriteLine("UI smoke passed. Evidence: "+root);
            return 0;
        } catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }

    private static void RunSfaPackageWindow(bool cancel, bool protection = false)
    {
        string fixture=Path.Combine(root,(protection?"protection-":"sfa-package-")+cancel);Directory.CreateDirectory(fixture);
        string input=protection?ProtectionReplyTests.Request:SfaPackageTests.Request;
        string reply=protection?ProtectionReplyTests.Reply:SfaPackageTests.Reply;
        string source=Path.Combine(fixture,"request.json");File.WriteAllText(source,input,new UTF8Encoding(false));
        AuthRequest request=protection?AuthRequest.FromProtectionFile(source):AuthRequest.FromSfaFile(source);
        CaptureStore store=new CaptureStore(Path.Combine(fixture,"sessions"));
        string result=null;bool cancelled=false;
        try {
            Func<AuthRequest,string,Func<string>,CancellationToken,CaptureStore,EntryPoints.CaptureHandler,string> exchange=protection?
                (Func<AuthRequest,string,Func<string>,CancellationToken,CaptureStore,EntryPoints.CaptureHandler,string>)EntryPoints.ExchangeProtection:EntryPoints.ExchangeSfa;
            result=exchange(request,source,delegate {return request.Vin;},CancellationToken.None,store,
                delegate(AuthRequest value,CaptureStore target,Func<string,PreparedReply> prepare) {
                    AuthWindow window=new AuthWindow(value,target,prepare);Exception uiFailure=null;
                    window.Loaded+=delegate {
                        try {Children(window).OfType<TextBox>().Single().Text=reply;Click(window,cancel?"取消":"提交验证");}
                        catch(Exception error) {uiFailure=error;window.Close();}
                    };
                    window.ShowDialog();if(uiFailure!=null) throw uiFailure;return window.Outcome;
                });
        }
        catch(OperationCanceledException) {cancelled=true;}
        Assert(cancelled==cancel && (cancel?result==null:result==reply),
            "programming SFA manual window hands off complete text only after submission; cancelled="+cancel);
        string saved=Path.Combine(fixture,"sessions",request.RequestId);
        Assert(cancel?!Directory.Exists(saved):store.ReadReply(request,saved)==reply,
            "programming SFA manual window persists only submitted responses; cancelled="+cancel);
    }

    private static void RunTokenManualHandoff(bool cancel)
    {
        const string vin="TEST0000000000000";
        const string input="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"TokenRequests\":[{\"Type\":\"vin_ecu-uid\",\"Features\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"ECU-UID\":\"0x1234\"}]}]}";
        const string reply="{\"VIN17\":\"TEST0000000000000\",\"MessageFormatVersion\":2,\"Status\":{\"Overall\":0,\"Detailed\":[]},\"TokenPackage\":[{\"Feature\":\"0x1\",\"DiagnosisAddress\":\"0x12\",\"TokenId\":\"123\",\"TokenRaw\":\"0x1234\",\"SigningCert\":\"0x5678\"}]}";
        string fixture=Path.Combine(root,"manual-token-"+cancel);
        Directory.CreateDirectory(fixture);
        string generated=Path.Combine(fixture,"generated-request.json");
        File.WriteAllText(generated,input,new UTF8Encoding(false));
        AuthRequest request=AuthRequest.FromTokenFile(generated);
        string sessions=Path.Combine(fixture,"sessions");
        CaptureStore store=new CaptureStore(sessions);
        object session=new object();
        using(TokenReplyRegistry registry=new TokenReplyRegistry(store,Path.Combine(fixture,"work"))) {
            string export=null;
            bool cancelled=false;
            try {
                export=EntryPoints.ExchangeToken(request,session,delegate {return vin;},CancellationToken.None,store,registry,
                    delegate(AuthRequest captured,CaptureStore target,Func<string,PreparedReply> prepare) {
                        AuthWindow window=new AuthWindow(captured,target,prepare);
                        Exception uiFailure=null;
                        window.Loaded+=delegate {
                            try {
                                TextBox box=Children(window).OfType<TextBox>().Single();
                                if(!cancel) {
                                    box.Text=reply.Replace(vin,"TEST0000000000001");
                                    Click(window,"提交验证");
                                    Assert(window.IsVisible && !Directory.Exists(Path.Combine(sessions,request.RequestId)),
                                        "manual SFA rejects a foreign VIN before storing or handing off the reply");
                                }
                                box.Text=reply;
                                Click(window,cancel?"取消":"提交验证");
                            }
                            catch(Exception error) {uiFailure=error;window.Close();}
                        };
                        window.ShowDialog();
                        if(uiFailure!=null) throw uiFailure;
                        return window.Outcome;
                    });
            }
            catch(OperationCanceledException) {cancelled=true;}
            Assert(cancelled==cancel,"manual SFA dialog result reaches the exchange; cancelled="+cancel);
            string responsePath;
            bool blocked=false;
            try {registry.TryAcquire(session,delegate {return vin;},out responsePath);}
            catch(InvalidOperationException) {blocked=true;}
            Assert(blocked,"manual SFA cannot be imported before successful request export; cancelled="+cancel);
            if(cancel) {
                Assert(export==null && !Directory.Exists(Path.Combine(sessions,request.RequestId)),
                    "manual SFA cancellation creates neither a saved response nor an export destination");
                return;
            }
            Assert(store.ReadReply(request,Path.Combine(sessions,request.RequestId))==reply,
                "manual SFA submission preserves the complete encrypted response");
            string exported=Path.Combine(export,request.DefaultFileName);
            File.Copy(generated,exported);
            registry.Confirm(session,export,exported);
            registry.FinishCapture(session,export,true);
            object importScope=new object();
            Assert(registry.TryAcquire(session,delegate {return vin;},out responsePath,importScope),
                "manual SFA becomes available to the import boundary after request export completes");
            Assert(File.ReadAllText(responsePath)==reply,
                "manual SFA import boundary receives the full response without conversion");
            bool wrongVehicle=false;
            try {registry.CheckParser(session,responsePath,delegate {return "TEST0000000000001";},true);}
            catch(InvalidOperationException) {wrongVehicle=true;}
            Assert(wrongVehicle,"manual SFA handoff rechecks the current vehicle before parsing");
            registry.CheckParser(session,responsePath,delegate {return vin;},true);
            registry.CheckParser(session,responsePath,delegate {return vin;},false);
            // Stop at file handoff: this fixture must never invoke a vehicle service or invent its result.
            registry.Release(responsePath);
            registry.FinishNativeImport(session,importScope);
            Assert(!File.Exists(responsePath),"manual SFA handoff removes its plaintext response on exit");
            bool consumed=false;
            try {registry.TryAcquire(session,delegate {return vin;},out responsePath);}
            catch(InvalidOperationException) {consumed=true;}
            Assert(consumed,"manual SFA response cannot be reused after the import scope ends");
            Assert(File.ReadAllText(generated)==input,"manual SFA leaves the generated request unchanged");
        }
    }

    private static void RunDeadlineWindow(int mode)
    {
        AuthRequest request=Request(false);bool prepared=false;
        string sessions=Path.Combine(root,"deadline-sessions-"+mode);
        AuthWindow window=new AuthWindow(request,new CaptureStore(sessions),delegate(string text) {
            prepared=true;
            Thread.Sleep(250);
            return new PreparedReply {TokenBytes=new byte[] {1,2,3}};
        },CancellationToken.None,TimeSpan.FromMilliseconds(150));
        bool watchdogExpired=false;
        DispatcherTimer watchdog=new DispatcherTimer {Interval=TimeSpan.FromSeconds(3)};
        watchdog.Tick+=delegate {watchdogExpired=true;watchdog.Stop();window.Close();};
        window.Loaded+=delegate {
            watchdog.Start();
            if(mode==0) return;
            Children(window).OfType<TextBox>().Single().Text="synthetic";
            if(mode==1) Thread.Sleep(250);
            Click(window,"提交验证");
        };
        window.ShowDialog();watchdog.Stop();
        Assert(!watchdogExpired && window.Outcome.Action==CaptureAction.TimedOut,"deadline closes reply dialog; mode="+mode);
        Assert(!Directory.Exists(Path.Combine(sessions,request.RequestId)),"expired reply is not persisted; mode="+mode);
        Assert(prepared==(mode==2),"deadline guards both submission and parsing completion; mode="+mode);
    }

    private static void RunCancelledWindow(bool alreadyCancelled)
    {
        using(CancellationTokenSource cancellation=new CancellationTokenSource()) {
            if(alreadyCancelled) cancellation.Cancel();
            AuthRequest request=Request(false);bool prepared=false;
            AuthWindow window=new AuthWindow(request,new CaptureStore(Path.Combine(root,"cancelled-sessions")),delegate(string text) {prepared=true;return null;},cancellation.Token);
            DispatcherTimer timeout=new DispatcherTimer {Interval=TimeSpan.FromSeconds(3)};
            bool timedOut=false;
            timeout.Tick+=delegate {timedOut=true;timeout.Stop();window.Close();};
            window.Loaded+=delegate {
                timeout.Start();
                if(!alreadyCancelled) ThreadPool.QueueUserWorkItem(delegate {cancellation.Cancel();});
            };
            window.ShowDialog();timeout.Stop();
            Assert(!timedOut && window.Outcome.Action==CaptureAction.Cancelled,"native cancellation closes dialog; alreadyCancelled="+alreadyCancelled);
            Assert(!prepared && !Directory.Exists(Path.Combine(root,"cancelled-sessions",request.RequestId)),"native cancellation performs no format preparation or persistence; alreadyCancelled="+alreadyCancelled);
        }
    }

    private static void RunResultWindow(bool accepted, bool diagnostic, bool trueWithError)
    {
        var native=new BMW.Rheingold.CoreFramework.Contracts.BoolResultObject {
            Result=accepted||trueWithError,ErrorCode=accepted?"":(trueWithError?"Exception":"AST00011"),ErrorCodeInt=accepted?0:5,
            ErrorMessage=accepted?"":"Server response: Need authentication",StatusCode=accepted?0:401
        };
        AuthRequest request=Request(false);
        if(!diagnostic) request=AuthRequest.Create("SecureToken",request.Payload,request.PayloadBytes,request.Vin,"request.json");
        NativeResultData result=diagnostic ? NativeResultData.ReadSec4Diag(new Sec4DiagResultCompletion(request,native,native,accepted)) : NativeResultData.Read(native);
        NativeResultWindow window=new NativeResultWindow(request,result);
        window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(300)};
        timer.Tick+=delegate {
            timer.Stop();
            try {
                TextBlock status=Children(window).OfType<TextBlock>().Single(t=>t.Name=="NativeVerdictStatus");
                Assert(status.FontWeight==FontWeights.Bold && status.Foreground==(accepted?AuthStatus.Success:AuthStatus.Error),
                    "native verdict uses bold "+(accepted?"green":"red"));
                Assert(status.Text==(diagnostic?(accepted?"验证通过":"验证失败"):(accepted?"导入成功":"导入失败")),"native verdict text follows original result");
                Assert(Children(window).OfType<TextBlock>().Any(t=>t.Text==(diagnostic ? (accepted?"诊断认证通过。":"诊断认证失败。") :
                    (accepted?"安全令牌已导入。":"安全令牌导入失败。"))),"result operation label follows the bound request kind");
                if(!accepted) Assert(Children(window).OfType<TextBlock>().Any(t=>t.Text=="错误代码："+native.ErrorCode+" (5)") &&
                    Children(window).OfType<TextBlock>().Any(t=>t.Text==native.ErrorMessage),"native code and message remain visible");
                window.UpdateLayout();
                RenderTargetBitmap screenshot=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                screenshot.Render(window);
                PngBitmapEncoder encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(screenshot));
                string name=diagnostic ? (trueWithError?"sec4diag-result-true-with-error.png":(accepted?"sec4diag-result-success.png":"sec4diag-result-error.png")) :
                    (accepted?"native-result-success.png":"native-result-error.png");
                using(FileStream file=File.Create(Path.Combine(root,name))) encoder.Save(file);
                Assert(native.Result==(accepted||trueWithError),"result presentation does not change native verdict");
            } catch(Exception error) {failure=error;}
            finally {window.Close();}
        };
        window.Loaded+=delegate {timer.Start();};
        window.ShowDialog();timer.Stop();
        if(failure!=null) throw failure;
    }
}
