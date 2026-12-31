using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Threading.Tasks;
using Microsoft.Win32;

class WebSmoke
{
    const BindingFlags B=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance;
    static object Field(object o,string key){return o.GetType().GetField(key,B).GetValue(o);}
    static async Task<string> Eval(object web,string code)
    {
        var task=(Task<string>)web.GetType().GetMethod("ExecuteScriptAsync").Invoke(web,new object[]{code});
        return await task;
    }
    static async Task<string> WaitForValue(object web, string script, string expected)
    {
        string value = null;
        for (int i = 0; i < 40; i++)
        {
            value = await Eval(web, script);
            if (value != null && value.Contains(expected)) return value;
            await Task.Delay(100);
        }
        throw new Exception("Timed out waiting for " + script + " -> " + value);
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        var dir=Path.Combine(Path.GetTempPath(),"LoL-WebSmoke");
        Directory.CreateDirectory(dir);
        File.Delete(Path.Combine(dir,"affinity.ini"));
        Environment.SetEnvironmentVariable("LOLOPTIMIZE_DATA",dir);
        var a=Assembly.LoadFrom(args[0]);
        var w=(Form)Activator.CreateInstance(a.GetType("PreloadWindow"),true);
        if(args.Contains("--startup-stall"))((Timer)Field(w,"webStartupTimer")).Interval=1800;
        w.ShowInTaskbar=false;w.StartPosition=FormStartPosition.Manual;w.Left=-12000;
        int result=1;
        w.Shown+=async delegate
        {
            try
            {
                if(args.Contains("--startup-stall"))
                {
                    for(int i=0;i<45;i++)
                    {
                        var retry=w.Controls.Find("retryWebInterface",true).FirstOrDefault(control=>control.Visible && control.Enabled);
                        if(retry!=null && (bool)Field(w,"webReady"))
                        {
                            var log=File.ReadAllText(Path.Combine(dir,"ui-startup-error.txt"));
                            if(!log.Contains("startup timeout"))throw new Exception("Failure was not the missing page acknowledgement");
                            Console.WriteLine("PASS startup without UI acknowledgement displays native recovery instead of a blank page");
                            result=0;
                            return;
                        }
                        await Task.Delay(100);
                    }
                    throw new Exception("Startup stall was not handled");
                }
                for(int i=0;i<120 && !(bool)Field(w,"webReady");i++)await Task.Delay(100);
                if(!(bool)Field(w,"webReady"))throw new Exception("WebView not ready");
                var web=Field(w,"web");
                await WaitForValue(web, "!!(S.init && S.state && $('coreSel'))", "true");
                if(w.Text!="LoL Optimizer")throw new Exception("Incorrect window caption: " + w.Text);
                await WaitForValue(web,"document.title==='LoL Optimizer' && document.querySelector('.brand b').textContent==='LoL Optimizer' && $('logo').naturalWidth>0", "true");
                if(args.Contains("--ui-recovery"))
                {
                    await CheckWebRecovery(web,w);
                    result=0;
                    return;
                }
                if(args.Contains("--nvidia-live"))
                {
                    await Eval(web,"go(8)");
                    await WaitForValue(web,"!!S.nvidiaLive", "true");
                    string option = args.Contains("--battery") ?
                        "[$('batteryStatus').textContent,$('batteryOn').disabled,$('batteryOff').disabled]" :
                        "[$('officialLatency').textContent,$('officialLatencyMode').value,$('officialLatencyApply').disabled]";
                    string shown = await Eval(web,option);
                    string expected = args.Contains("--unavailable") ? "全局设置，可操作全局开关。\",true,true" :
                        args.Contains("--battery") ? "全局设置实读\",false,true" : "NVIDIA App 实时读数\",\"2\",false";
                    if(!shown.Contains(expected))throw new Exception("Unexpected live driver controls " + shown);
                    Console.WriteLine("PASS live NVIDIA controls " + shown);
                    result=0;
                    return;
                }
                if(args.Contains("--resources"))
                {
                    await CheckResources(web, a, w);
                    result=0;
                    return;
                }
                if(args.Contains("--preset"))
                {
                    await CheckGraphicsPreset(web,w);
                    result=0;
                    return;
                }
                if (args.Contains("--settings"))
                {
                    // A home page style once hid these three, so check that each can really be clicked.
                    var buttons = await Eval(web, "go(0);['winMin','winMax','winClose'].map(id=>{const b=$(id),r=b.getBoundingClientRect(),s=getComputedStyle(b.parentElement);return r.width>20&&r.right<=innerWidth&&r.right>innerWidth-140&&r.top<20&&s.opacity==='1'&&b.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2))}).join()");
                    if (buttons != "\"true,true,true\"") throw new Exception("Window buttons are not reachable: " + buttons);
                    Console.WriteLine("PASS minimize, maximize and close are visible and clickable on the home page");
                    await CheckSettings(web, a, w);
                    result = 0;
                    return;
                }
                foreach(string step in new[]{"go(2)","document.querySelector('[data-cpu=\"2\"]').click()","$('btnRecommend').click()","go(4)","go(6)","$('segLang').querySelectorAll('button')[3].click()","$('segLang').querySelectorAll('button')[0].click()"})
                {
                    await Eval(web,step);
                    await Task.Delay(600);
                    string output=await Eval(web,"[S.page,$('coreSel').innerText,$('crumb').innerText,$('detected').textContent,$('clientActive').innerText]");
                    Console.WriteLine(step+" "+output);
                    if(output=="null" || (step=="go(2)" && !output.Contains("P7")) ||
                        (step.Contains("data-cpu") && !output.Contains("CPU 2 ")) ||
                        (step.Contains("btnRecommend") && !output.Contains("CPU 14 ")) ||
                        (step=="go(6)" && !output.Contains("当前客户端")) ||
                        (step.Contains("[3]")&&!output.Contains("Settings")))throw new Exception("failed "+step);
                }
                if(args.Contains("--rtss"))
                {
                    await Eval(web,"go(4)");
                    await Task.Delay(750);
                    var osd=a.GetType("SystemTweaks").GetMethod("Osd",BindingFlags.Static|BindingFlags.NonPublic);
                    Func<bool> read=()=> (bool)osd.Invoke(null,new object[]{null});
                    bool before=read();
                    try
                    {
                        for(int i=0;i<2;i++)
                        {
                            await Eval(web,"document.querySelector('[data-act=osd]').click()");
                            await Task.Delay(750);
                            bool now=read();
                            Console.WriteLine("RTSS SDK "+now);
                            if(now!=(i==0?!before:before))throw new Exception("OSD mismatch");
                        }
                    }
                    finally { if(read()!=before)osd.Invoke(null,new object[]{before}); }
                }
                result=0;
            }
            catch(Exception e){Console.WriteLine(e);}
            finally{w.Close();}
        };
        Application.Run(w);
        return result;
    }

    static async Task CheckResources(object web, Assembly assembly, Form window)
    {
        await Eval(web,"setUi('language','zh');setUi('closeToTray',true);go(1)");
        await WaitForValue(web,"!!(S.clients&&S.clients.riot.ready&&S.clients.cn.ready)","true");
        await Eval(web,"$('btnAutoSearch').click()");
        await WaitForValue(web,"$('toasts').textContent","已找到国服和国际服");
        Console.WriteLine("PASS automatic search locates both clients");
        await Eval(web,"send('set',{key:'bind',value:false});send('set',{key:'automatic',value:false});send('set',{key:'shaders',value:true});send('set',{key:'shared',value:true});send('map',{value:2})");
        for(int i=0;i<3;i++)
        {
            string id=i==1?"riot":"cn";
            await Eval(web,"send('client',{id:'"+id+"'})");
            await WaitForValue(web,"!!S.clients."+id+".current","true");
            await Eval(web,"$('btnInspect').click()");
            string locale=id=="cn"?"zh_CN":"en_US";
            string result=await WaitForValue(web,"$('inspectLine').textContent",locale);
            if(!result.Contains("8/8"))throw new Exception("Inspections must read 8/8 installed resources: "+result);
            await WaitForValue(web,"$('files').textContent","Map11."+locale+".wad.client");
            Console.WriteLine("PASS resources "+id+" "+result);
        }
        var tray=Field(window,"tray");
        var icon=(NotifyIcon)Field(tray,"icon");
        if(icon.Text!="LoL Optimizer")throw new Exception("Incorrect tray caption: " + icon.Text);
        if(!window.Visible||!icon.Visible)throw new Exception("Tray icon missing before first minimize");
        var shellFlag=icon.GetType().GetField("added",B);
        if(shellFlag!=null && !(bool)shellFlag.GetValue(icon))throw new Exception("Tray icon was not registered at startup");
        bool balloonShown=false;
        icon.BalloonTipShown+=delegate {balloonShown=true;};
        window.ShowInTaskbar=true;
        await Eval(web,"$('winMin').click()");
        for(int i=0;i<20 && window.Visible;i++)await Task.Delay(100);
        if(window.Visible||window.IsDisposed||!icon.Visible)throw new Exception("Minimize did not park this window");
        await Task.Delay(450);
        if(balloonShown)throw new Exception("Unexpected tray balloon");
        window.ShowInTaskbar=false;
        tray.GetType().GetMethod("Restore",B).Invoke(tray,null);
        Console.WriteLine("PASS minimize parks before any close and does not show a tray balloon");
        await Eval(web,"send('win',{action:'close'})");
        for(int i=0;i<20&&window.Visible;i++)await Task.Delay(100);
        if(window.Visible||window.IsDisposed||!icon.Visible)throw new Exception("Close to tray did not park this window");
        if(shellFlag!=null && !(bool)shellFlag.GetValue(icon))throw new Exception("Tray icon registration is absent");
        Console.WriteLine("PASS real WebView close hides the active window and registers its tray icon");
        var type=assembly.GetType("PreloadProgram");
        uint message=(uint)type.GetField("ShowWindowMessage",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        if(message==0)throw new Exception("Restore message registration failed");
        var args=new object[]{Message.Create(window.Handle,(int)message,IntPtr.Zero,IntPtr.Zero)};
        window.GetType().GetMethod("WndProc",B).Invoke(window,args);
        if(!window.Visible||!icon.Visible)throw new Exception("Window or persistent tray icon is missing after restore");
        Console.WriteLine("PASS tray icon is present before minimize and stays visible after restore");
    }

    static async Task CheckWebRecovery(object web, Form window)
    {
        // First crash: the window rebuilds WebView2 by itself.
        Crash(web);
        for(int i=0;i<100 && (ReferenceEquals(Field(window,"web"),web) || !(bool)Field(window,"webReady"));i++)await Task.Delay(100);
        var reloaded=Field(window,"web");
        if(ReferenceEquals(reloaded,web)||!(bool)Field(window,"webReady"))throw new Exception("WebView2 did not reload itself after the first renderer crash");
        await WaitForValue(reloaded,"document.title==='LoL Optimizer' && !!S.state && $('boot').classList.contains('gone')","true");
        if(window.Controls.Find("retryWebInterface",true).Any(control=>control.Visible))throw new Exception("Retry button shown although the reload succeeded");
        Console.WriteLine("PASS first renderer crash reloads the interface automatically");
        // Second crash within a minute: ask the user instead of looping.
        Crash(reloaded);
        Control retry=null;
        for(int i=0;i<50 && retry==null;i++)
        {
            retry=window.Controls.Find("retryWebInterface",true).FirstOrDefault(control=>control.Visible && control.Enabled);
            if(retry==null)await Task.Delay(100);
        }
        if(retry==null)throw new Exception("No recovery action appeared after a second crash");
        ((Button)retry).PerformClick();
        for(int i=0;i<100 && !(bool)Field(window,"webReady");i++)await Task.Delay(100);
        var recovered=Field(window,"web");
        if(!(bool)Field(window,"webReady")||ReferenceEquals(recovered,reloaded))throw new Exception("WebView2 did not restart in this window");
        await WaitForValue(recovered,"document.title==='LoL Optimizer' && !!S.state && $('boot').classList.contains('gone')","true");
        if(retry.Visible)throw new Exception("Recovery surface still covers the loaded page");
        Console.WriteLine("PASS second crash offers native recovery and restarts the interface without exiting the app");
        var recover = window.GetType().GetMethod("RecoverWebInterface",B);
        recover.Invoke(window,new object[]{"test event"});
        recover.Invoke(window,new object[]{"duplicate event"});
        if(retry.Visible)throw new Exception("Duplicate notification counted as another crash");
        for(int i=0;i<100 && !(bool)Field(window,"webReady");i++)await Task.Delay(100);
        if(!(bool)Field(window,"webReady") || ReferenceEquals(Field(window,"web"),recovered))
            throw new Exception("Automatic recovery did not reset after manual retry");
        Console.WriteLine("PASS duplicate notifications after manual retry trigger one automatic recovery");
    }

    static void Crash(object web)
    {
        var core=web.GetType().GetProperty("CoreWebView2").GetValue(web,null);
        var call=core.GetType().GetMethod("CallDevToolsProtocolMethodAsync");
        var crash=(Task)call.Invoke(core,new object[]{"Page.crash","{}"});
        GC.KeepAlive(crash.ContinueWith(failed => { if(failed.IsFaulted) GC.KeepAlive(failed.Exception); }));
    }

    static async Task CheckSettings(object web, Assembly assembly, Form window)
    {
        await Eval(web,"go(2)");
        await WaitForValue(web,"!S.state.bind&&!S.state.boost&&S.state.core===S.init.recommended", "true");
        await WaitForValue(web,"$('affState').contains($('btnRecal')) && $('btnRecommend').closest('.cores-head') && $('btnProbe').closest('.core-probe-actions') && !document.querySelector('.page.on').textContent.includes('关闭绑定并恢复推荐')", "true");
        await WaitForValue(web,"!$('resetPreload') && !$('winMin').dataset.tip && !$('winClose').dataset.tip", "true");
        var preferences = assembly.GetType("AffinityPreferences");
        string prefsPath=Path.Combine(Environment.GetEnvironmentVariable("LOLOPTIMIZE_DATA"),"affinity.ini");
        foreach(bool enabled in new[]{true,false})
        {
            string flag=enabled?"true":"false";
            await Eval(web,"for (const key of ['bind','boost']) document.querySelector('#affRows [data-key='+key+']').click()");
            await WaitForValue(web,"S.state.bind==="+flag+" && S.state.boost==="+flag,"true");
            var saved = Activator.CreateInstance(preferences,B,null,new object[]{prefsPath},null);
            preferences.GetMethod("Load",B).Invoke(saved,null);
            if((bool)Field(saved,"Enabled")!=enabled || (bool)Field(saved,"BoostPriority")!=enabled)
                throw new Exception("Thread toggles failed to persist");
        }
        Console.WriteLine("PASS three core actions and saved binding/priority with new defaults off");
        await Eval(web, "setUi('language','zh');go(6)");
        foreach (var locale in new[] { new[] { "zh-Hant", "國服", "切換用戶端" },
            new[] { "ja", "中国版 WeGame", "クライアントを切り替え" },
            new[] { "en", "China (WeGame)", "Switch client" }, new[] { "zh", "国服 WeGame", "切换客户端" } })
        {
            await Eval(web, "setUi('language','"+locale[0]+"')");
            await WaitForValue(web, "$('clientChoice').options[0].textContent", locale[1]);
            Console.WriteLine("PASS locale " + locale[0] + " " +
                await Eval(web, "[$('crumb').innerText,$('clientChoice').options[0].textContent,$('segTheme').querySelector('button').innerText]"));
        }
        var original=window.Size;
        window.Size=new System.Drawing.Size(700,520);
        await Task.Delay(250);
        var narrow=await Eval(web,"innerWidth");
        window.Size=original;
        await Task.Delay(250);
        var wide=await Eval(web,"innerWidth");
        if(Int32.Parse(narrow)>=Int32.Parse(wide))throw new Exception("WebView did not resize");
        Console.WriteLine("PASS resize "+narrow+" -> "+wide);
        await WaitForValue(web,"typeof S.startup === 'string'","true");
        Console.WriteLine("Startup task status "+await Eval(web,"S.startup"));

        await Eval(web, "go(4)");
        await WaitForValue(web, "!!document.querySelector('#rtssRows [data-act=osd]')", "true");
        await WaitForValue(web, "$('rtssRows').closest('details').open", "true");
        await Eval(web, "$('rtssRows').closest('details').querySelector('summary').click()");
        await WaitForValue(web, "!$('rtssRows').closest('details').open", "true");
        await Eval(web, "$('rtssRows').closest('details').querySelector('summary').click()");
        await WaitForValue(web, "$('rtssRows').closest('details').open", "true");
        await WaitForValue(web,"$('rtssRows').closest('details').querySelector('summary').textContent.includes('MSI Afterburner') && $('otherOverlayCards').querySelectorAll('.row').length>=OVERLAY_CATALOG.length && $('otherOverlayCards').querySelectorAll('.row:not(.dim)').length>=S.tools.otherOverlays.length", "true");
        Console.WriteLine("PASS RTSS group folds and reopens");

        await Eval(web, "document.querySelector('#nav [data-page=\"7\"]').click()");
        await WaitForValue(web, "S.page===7 && $('crumb').querySelector('h1').textContent==='一键优化' && !!(S.graphicsPreset?.canApply && $('applyGraphicsPreset').disabled===(S.graphicsPreset.playing || S.graphicsPreset.rows.every(r=>r.on)) && $('undoGraphicsPreset'))", "true");
        await WaitForValue(web, "[...$('nav').querySelectorAll('.nav-item span')].every(x=>x.textContent!=='NVIDIA')", "true");
        Console.WriteLine("PASS one-click controls and hardware-only NVIDIA navigation");
        await WaitForValue(web,"['禁用全屏优化','窗口化游戏优化','高性能 GPU','驱动版本','保持当前设置'].every(s=>document.querySelector('.page.on').textContent.includes(s))", "true");

        await Eval(web, "go(3)");
        await WaitForValue(web, "['polling','storageTft','storageCross'].every(id=>{const b=document.querySelector('[data-act='+id+']');return b&&!b.disabled;})", "true");
        await WaitForValue(web,"['fso','windowed','gpu'].every(id=>!!document.querySelector('#sysRows .preset [data-act='+id+']')) && !!document.querySelector('#storageRows button.caution[data-act=storageCross]')", "true");
        await WaitForValue(web,"$('storageRows').firstElementChild.querySelector('[data-act=storageCross]')!==null && !!($('storageRows').compareDocumentPosition($('btnRestoreAll')) & Node.DOCUMENT_POSITION_FOLLOWING)", "true");
        Console.WriteLine("PASS Windows recommendations and Cross action have distinct emphasis");
        await WaitForValue(web, "!!(S.advanced && S.advanced.power)", "true");
        Console.WriteLine("PASS power found " + await Eval(web, "S.advanced.power"));
        await WaitForValue(web,"$('powerPlanControls').disabled===S.advanced.laptop && $('oemPowerRow').hidden!==S.advanced.laptop", "true");
        Console.WriteLine("PASS desktop/laptop power separation " + await Eval(web,"[S.advanced.laptop,S.advanced.oemPowerName]"));
        await Eval(web,"go(8)");
        await WaitForValue(web,"!!(S.advanced?.cn && S.advanced.riot)","true");
        await WaitForValue(web,"document.querySelector('#nvidiaPerformance .rows').firstElementChild.id==='driverConfig'","true");
        await WaitForValue(web,"!$('driverConfig').classList.contains('preset') && !$('latencyRow').classList.contains('preset') && !$('fps-cn').classList.contains('preset') && !!$('batteryRow').querySelector('.help')","true");
        await WaitForValue(web,"$('nvidiaPerformance').contains($('hardwareOverlayActions')) && $('mouseHardware').contains($('mouseTools'))", "true");
        await WaitForValue(web,"['nvOpen','nvStats','nvFilters','nvApp'].every(id=>{ const a=$('toolRows').querySelector('[data-act='+id+']'), b=$('hardwareOverlayActions').querySelector('[data-act='+id+']'); return a&&b&&a.disabled===b.disabled; })", "true");
        await WaitForValue(web,"(()=>{ const old=send, seen=[]; send=(t,m)=>seen.push(t+':'+m.id); try { for(const id of ['nvOpen','nvStats','nvFilters','nvApp']){const a=$('toolRows').querySelector('[data-act='+id+']'),b=$('hardwareOverlayActions').querySelector('[data-act='+id+']'); if(!a.disabled){a.click();b.click();}} return seen.length>0&&seen.every((v,i)=>v===seen[i^1]); } finally{send=old;} })()", "true");
        Console.WriteLine("PASS separate NVIDIA overlay layouts share availability and action IDs");
        Console.WriteLine("Hardware/overlay navigation mean ms " + await Eval(web,"(()=>{const started=performance.now();for(let i=0;i<20;i++){go(4,true);go(8,true);}return (performance.now()-started)/40;})()"));
        Console.WriteLine("PASS device discovery " + await Eval(web, "[S.advanced.devices,S.advanced.mouseTools.map(x=>x.title)]"));
        Console.WriteLine("Driver readback " + await Eval(web,"[S.advanced.cn,S.advanced.riot]"));
        if(await Eval(web,"!!S.advanced.cn.shared")=="true")
        {
            // One driver profile serves both clients: a single frame-rate row, no client picker.
            await WaitForValue(web,"!$('fps-cn').hidden&&$('fps-riot').hidden&&$('driverClient').hidden&&!$('fps-cn').querySelector('[data-fps=fpsApply]').disabled","true");
            Console.WriteLine("PASS shared driver profile shows one frame-rate row that can be applied");
        }
        else
        {
            await Eval(web,"$('driverClient').value='riot';renderDriverControls()");
            await WaitForValue(web,"$('fps-cn').hidden&&!$('fps-riot').hidden","true");
            await Eval(web,"$('driverClient').value='cn';renderDriverControls()");
            await WaitForValue(web,"!$('fps-cn').hidden&&$('fps-riot').hidden","true");
        }
        await WaitForValue(web,"$('officialLatencyRow').hidden && document.querySelectorAll('#nvidiaPerformance .row:not([hidden]) #latencyMode').length===1","true");
        Console.WriteLine("PASS one low latency row");
        Console.WriteLine("Low latency "+await Eval(web,"[S.advanced.latencyCn,S.advanced.latencyRiot]"));
        await Eval(web, "$('fps-cn').querySelector('input').value=237;$('fps-cn').querySelector('[data-fps=fpsTarget]').click()");
        await WaitForValue(web, "S.advanced.cn.target===237 && (S.advanced.cn.shared ? S.advanced.riot.target===237 : S.advanced.riot.target!==237)", "true");
        await Eval(web, "$('fps-cn').querySelector('input').value=240;$('fps-cn').querySelector('[data-fps=fpsTarget]').click()");
        await WaitForValue(web, "S.advanced.cn.target===240","true");
        Console.WriteLine("PASS per-client target save and reset");
        await Eval(web, "go(8)");
        bool mouseOpened = false;
        using (var timer = new Timer { Interval = 100 })
        {
            timer.Tick += delegate
            {
                Form dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.GetType().Name == "MousePollingWindow");
                if (dialog == null) return;
                mouseOpened = true;
                dialog.Close();
            };
            timer.Start();
            await Eval(web, "document.querySelector('[data-act=polling]').click()");
            for (int i = 0; i < 30 && !mouseOpened; i++) await Task.Delay(100);
        }
        if (!mouseOpened) throw new Exception("Mouse dialog did not open");
        var rate = assembly.GetType("MousePollingWindow").GetMethod("Rate", BindingFlags.Static | BindingFlags.NonPublic);
        if ((double)rate.Invoke(null, new object[] { 5000, 5d }) != 1000d)
            throw new Exception("Incorrect sample rate");
        Console.WriteLine("PASS settings entries, measurement dialog and sample math");

        await Eval(web, "go(6)");
        await WaitForValue(web, "!!(S.clients&&S.clients.riot.ready&&S.clients.cn.ready)", "true");
        await Eval(web, "send('set',{key:'bind',value:false});send('set',{key:'automatic',value:false})");
        await WaitForValue(web, "!S.state.bind&&!S.state.automatic", "true");
        foreach (string id in new[] {"riot", "cn"})
        {
            await Eval(web, "$('clientChoice').value='" + id + "';drawClientChoice();$('clientApply').click()");
            await WaitForValue(web, "!!(S.clients&&S.clients." + id + ".current)", "true");
            Console.WriteLine("PASS client switch " + await Eval(web, "$('clientActive').innerText+' '+$('clientPath').innerText"));
        }
        await Eval(web,"go(1)");
        await WaitForValue(web,"Array.from($('preloadClient').options).some(x=>x.value==='riot'&&!x.disabled)","true");
        await Eval(web,"$('preloadClient').value='riot';$('preloadClient').dispatchEvent(new Event('change'))");
        await WaitForValue(web,"!!S.clients.riot.current","true");
        await Eval(web,"$('preloadClient').value='cn';$('preloadClient').dispatchEvent(new Event('change'))");
        await WaitForValue(web,"!!S.clients.cn.current","true");
        Console.WriteLine("PASS preload client dropdown round trip");
        await Eval(web,"send('set',{key:'automatic',value:true});send('set',{key:'bind',value:true});go(2)");
        await WaitForValue(web,"S.state.automatic&&S.state.bind&&!$('btnProbe').disabled","true");
        await Eval(web,"$('btnProbe').click()");
        await WaitForValue(web,"S.state.probing&&$('btnProbe').disabled","true");
        for(int i=0;i<160;i++)
        {
            if(await Eval(web,"!!S.probeResult")=="true")break;
            await Task.Delay(150);
        }
        await WaitForValue(web,"!!S.probeResult&&!S.state.probing&&S.state.automatic&&S.state.bind","true");
        Console.WriteLine("PASS core probe completes and retains auto settings "+await Eval(web,"[S.probeResult.core,S.probeResult.summary]"));
    }

    static async Task CheckGraphicsPreset(object web, Form window)
    {
        await WaitForValue(web, @"(()=> {
          const real=S.state;
          onState({...real,coachPaused:true,canStart:false,bind:true,automatic:true});
          const protectedGame=$('heroTitle').textContent.includes('海斗助手兼容模式') && $('btnRecal').disabled &&
            $('btnStart').disabled && $('affLine').textContent.includes('逐帧记录');
          onState(real);
          if(!protectedGame || $('btnRecal').disabled) return false;
          const card=$('coachCard');
          onCoach({components:true,enabled:true,matches:[{connected:true,failedCards:3},{connected:true,shownCards:1,rtss:true}]});
          if(!card.textContent.includes('推荐卡片渲染失败') || !card.textContent.includes('推荐卡片已渲染')) return false;
          onCoach({}); if(!card.hidden) return false;
          onCoach({components:true,enabled:true,settingsAt:'2026-12-31 02:04:37',matches:[
            {at:'2026-12-30 22:19:21',enabled:true,requestAt:'2026-12-30 22:19:32'},
            {at:'2026-12-25 20:04:52',requestAt:'2026-12-25 20:05:01',overlayStarted:true,connected:true,rtss:true}]});
          if(card.hidden || !card.textContent.includes('未见连接成功记录') || !card.textContent.includes('覆盖层已连接') ||
              !card.textContent.includes('当时检测到 RTSS') || !card.textContent.includes('该局已开启')) return false;
          onCoach({components:true,enabled:true,matches:[{at:'2026-12-31 00:15:00',timedOut:true,requestAt:'2026-12-31 00:15:10'}]});
          if(!card.textContent.includes('覆盖层连接超时') || card.textContent.includes('未见连接成功记录')) return false;
          onCoach({components:true,enabled:true,matches:[{at:'2026-12-31 01:00:00',enabled:false}]});
          return card.textContent.includes('该局未开启') && !card.textContent.includes('覆盖层已连接') &&
            !card.textContent.includes('当时检测到 RTSS') && $('coachBadge').textContent.includes('已开启');
        })()", "true");
        Console.WriteLine("PASS coach status separates current preferences from past attempts");
        const string sample = @"(()=> {
          const r={source:'frames',avg:180,from:0,every:1,length:29,away:[[8,9]],fps:Array(30).fill(200),peak:Array(30).fill(6),
            load:[['League of Legends',2],['LoL-Optimize.exe',1],['Tool',.5],['LeagueClientUx',.33],['LeagueClientUxRender',.11]],low5:[190,null,null,80,120,20]};
          r.fps[7]=5; r.fps[12]=null; r.fps[16]=80; r.fps[26]=2;
          const trend=reportDetail({...r,on:{core:12},clock:[[5,2.88],[25,2.87],[45,2.22],[65,2.09],[85,2.02]]},{});
          if (!trend.includes('CPU 12') || !trend.includes('2.88 → 2.02 GHz') || trend.includes('处理器后期降频')) return false;
          const html=reportDetail(r,{});
          if (html.includes('对局时关闭大厅偏好') || !reportDetail({...r,on:{closeLobby:false},activity:Array(12).fill({span:2.5,lobby:0})},{}).includes('大厅采样平均占用 0.00')) return false;
          if (!html.includes('0:15 · 176 FPS') || !html.includes('1% Low 80') || html.includes('League of Legends') ||
            html.includes('LoL-Optimize') || !html.includes('Tool 0.50') || !html.includes('大厅进程平均占用 0.44') || !html.includes('没有后台') ||
            frameWindow(r,7) || frameWindow(r,12) || frameWindow(r,26) || lowWindows({...r,source:'log'})) return false;
          r.activity=[{t:16,span:2.5,background:1.3,lobby:.8,top:'<tool>',cores:.5,watts:85.1,util:0,mhz:null},
            {t:20,span:2.5,background:1,lobby:0,watts:120}];
          r.activity[1].cores=0;
          r.samples=JSON.stringify(r.activity); delete r.activity; readSamples(r);
          const bad={samples:'bad'};readSamples(bad);
          if (bad.activity || r.samples || r.activity.length!==2) return false;
          const text=windowDetail(r,frameWindow(r,17));
          return text.includes('85.1 W') && text.includes('0%') && !text.includes('MHz') && !text.includes('120 W')
            && text.includes('&lt;tool&gt;') && text.includes('大厅合计 0.80') && !text.includes('前 15 秒均值');
        })()";
        await WaitForValue(web, sample,"true");
        Console.WriteLine("PASS low windows, focus gaps, legacy background, GPU samples and escaped process names");
        // A measured peak is not an FPS cap. Count transitions, not repeated polls.
        const string detail = "reportDetail({source:'frames',avg:234,highest:240,lowest:90,low01:100," +
            "hitches:1,hitch:[[39.4,23]],bindingEvents:[[40,2,12],[40.5,3,12],[50,2,12],[50.5,3,12]]," +
            "on:{maskConflicts:3,cap:0}},{})";
        await WaitForValue(web, "(()=>{const s="+detail+";return s.includes('1/2') && s.includes('全部已恢复') && !s.includes('帧率上限') && !s.includes('接近驱动上限')})()", "true");
        await WaitForValue(web,detail.Replace("cap:0","cap:240")+".includes('平均帧率接近驱动上限')","true");
        await WaitForValue(web,"segSet($('latencyMode'),2);segSet($('latencyMode'),-1);$('latencyMode').querySelector('.thumb').hidden", "true");
        Console.WriteLine("PASS known driver cap only, affinity recovery and neutral latency marker");
        var root=Path.Combine(Path.GetTempPath(),"LoL-GraphicsPreset-"+Guid.NewGuid().ToString("N"));
        var game=Path.Combine(root,"Game");
        var shipping=Path.Combine(game,@"DATA\FINAL\Maps\Shipping");
        Directory.CreateDirectory(shipping);
        var exe=Path.Combine(game,"League of Legends.exe");
        File.WriteAllText(exe,"");
        ((Timer)Field(window,"liveTimer")).Stop();
        window.GetType().GetMethod("UseGameDirectory",B).Invoke(window,new object[]{game});
        const string originalLayers="~ HIGHDPIAWARE";
        const string originalGraphics="AutoHDREnable=1;GpuPreference=1;SwapEffectUpgradeEnable=0;";
        using(var layers=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"))
        using(var graphics=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
        {
            layers.SetValue(exe,originalLayers);
            graphics.SetValue(exe,originalGraphics);
            try
            {
                await Eval(web,"go(7)");
                await WaitForValue(web,"!!(S.graphicsPreset?.canApply && !S.graphicsPreset.canUndo)","true");
                await Eval(web,"$('applyGraphicsPreset').click()");
                await WaitForValue(web,"!!(S.graphicsPreset.canUndo && S.graphicsPreset.rows.every(x=>x.on))","true");
                string savedLayers=(string)layers.GetValue(exe), savedGraphics=(string)graphics.GetValue(exe);
                if(!savedLayers.Contains("HIGHDPIAWARE")||!savedLayers.Contains("DISABLEDXMAXIMIZEDWINDOWEDMODE")||
                    !savedGraphics.Contains("AutoHDREnable=1;")||!savedGraphics.Contains("GpuPreference=2;")||!savedGraphics.Contains("SwapEffectUpgradeEnable=1;"))
                    throw new Exception("Preset write did not preserve original settings");
                await Eval(web,"$('undoGraphicsPreset').click()");
                await WaitForValue(web,"!S.graphicsPreset.canUndo && S.graphicsPreset.rows.every(x=>!x.on)","true");
                if((string)layers.GetValue(exe)!=originalLayers || (string)graphics.GetValue(exe)!=originalGraphics)
                    throw new Exception("Preset restore did not recover the original values");
                Console.WriteLine("PASS one-click apply and rollback against isolated registry entries");
                await Eval(web,"go(3)");
                await WaitForValue(web,"S.page===3 && !!document.querySelector('#sysRows [data-act=windowed]')","true");
                await Eval(web,"document.querySelector('#sysRows [data-act=windowed]').click()");
                await WaitForValue(web,"S.system.find(r=>r.id==='windowed').on","true");
                await WaitForValue(web,"!S.system.find(r=>r.id==='gpu').saved","true");
                await Eval(web,"document.querySelector('#sysRows [data-act=gpu]').click()");
                await WaitForValue(web,"S.system.find(r=>r.id==='gpu').on","true");
                await Eval(web,"document.querySelector('#sysRows [data-undo=windowed]').click()");
                await WaitForValue(web,"!S.system.find(r=>r.id==='windowed').on","true");
                var partial=(string)graphics.GetValue(exe);
                if(partial!="AutoHDREnable=1;GpuPreference=2;SwapEffectUpgradeEnable=0;")throw new Exception("Windowed restore also changed GPU: "+partial);
                await WaitForValue(web,"!S.system.find(r=>r.id==='windowed').saved && S.system.find(r=>r.id==='gpu').saved","true");
                await Eval(web,"document.querySelector('#sysRows [data-undo=gpu]').click()");
                await WaitForValue(web,"!S.system.find(r=>r.id==='gpu').saved","true");
                if((string)graphics.GetValue(exe)!=originalGraphics)throw new Exception("GPU restore did not recover original");
                Console.WriteLine("PASS system switches and independent rollback preserve Auto HDR");
                await Eval(web,"document.querySelector('#sysRows [data-act=fso]').click()");
                await WaitForValue(web,"S.system.find(r=>r.id==='fso').saved","true");
                await Eval(web,"document.querySelector('#sysRows [data-undo=fso]').click()");
                await WaitForValue(web,"!S.system.find(r=>r.id==='fso').saved","true");
                if((string)layers.GetValue(exe)!=originalLayers) throw new Exception("DPI changed after FSO restore");
                Console.WriteLine("PASS FSO switch restores the exact original DPI flag");
                await Eval(web,"window.previousSystemRequest=S.systemRequest");
                graphics.SetValue(exe,"GpuPreference=0;AutoHDREnable=1;");
                await Eval(web,"document.querySelector('#sysRows [data-act=gpu]').click()");
                await WaitForValue(web,"S.systemRequest>window.previousSystemRequest","true");
                if((string)graphics.GetValue(exe)!="GpuPreference=0;AutoHDREnable=1;")throw new Exception("stale system page changed GPU");
                await Eval(web,"send('act',{id:'gpu',request:window.previousSystemRequest})");
                await WaitForValue(web,"S.systemRequest>window.previousSystemRequest+1","true");
                if((string)graphics.GetValue(exe)!="GpuPreference=0;AutoHDREnable=1;")throw new Exception("stale request accepted");
                Console.WriteLine("PASS external edit and stale request rejected");
            }
            finally
            {
                layers.DeleteValue(exe,false);
                graphics.DeleteValue(exe,false);
                File.Delete(exe);
                foreach(string folder in new[]{shipping,Path.GetDirectoryName(shipping),Path.Combine(game,@"DATA\FINAL"),Path.Combine(game,"DATA"),game,root})
                    Directory.Delete(folder,false);
            }
        }
    }
}

