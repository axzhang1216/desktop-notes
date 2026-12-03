using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DesktopNotes;

public static class Verify {
    static readonly List<string> checks=new List<string>();
    static string folder;
    static void Check(bool condition,string name) { if(!condition) throw new Exception(name); checks.Add("PASS "+name); }
    static void Pump(int milliseconds=80) { var frame=new DispatcherFrame(); var t=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(milliseconds) }; t.Tick+=(s,e)=> { t.Stop(); frame.Continue=false; }; t.Start(); Dispatcher.PushFrame(frame); }
    static FrameworkElement Find(DependencyObject parent,string id) { if(AutomationProperties.GetAutomationId(parent)==id) return parent as FrameworkElement; for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++) { var found=Find(VisualTreeHelper.GetChild(parent,i),id); if(found!=null) return found; } return null; }
    static void Click(NotesWindow w,string id) { var b=Find(w,id) as Button; if(b==null) throw new Exception("Missing button "+id); b.Focus(); b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump(); }
    static void Input(NotesWindow w,string id,string text) { var input=Find(w,id) as TextBox; if(input==null) throw new Exception("Missing input "+id); input.Text=text; }
    static void Capture(NotesWindow w,string name) { w.UpdateLayout(); Pump(); var bitmap=new RenderTargetBitmap((int)w.ActualWidth*2,(int)w.ActualHeight*2,192,192,PixelFormats.Pbgra32); var visual=new DrawingVisual(); using(var drawing=visual.RenderOpen()) { drawing.DrawRectangle(w.Background,null,new Rect(0,0,w.ActualWidth,w.ActualHeight)); drawing.DrawRectangle(new VisualBrush((Visual)w.Content),null,new Rect(0,0,w.ActualWidth,w.ActualHeight)); } bitmap.Render(visual); var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using(var file=File.Create(Path.Combine(folder,name+".png"))) encoder.Save(file); }
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr hWnd,bool bRevert);
    [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr hMenu);
    [DllImport("user32.dll")] static extern int GetMenuItemID(IntPtr hMenu,int nPos);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd,int msg,IntPtr wParam,IntPtr lParam);
    static string VisualText(DependencyObject node) {
        var sb=new StringBuilder(); WalkText(node,sb); return sb.ToString();
    }
    static void WalkText(DependencyObject node,StringBuilder sb) {
        var text=node as TextBlock;
        if(text!=null) { sb.AppendLine(text.Text); foreach(var inline in text.Inlines) { var run=inline as Run; if(run!=null) sb.AppendLine(run.Text); } }
        foreach(object child in LogicalTreeHelper.GetChildren(node)) { var next=child as DependencyObject; if(next!=null) WalkText(next,sb); }
    }
    static string SampleBrief(string date,string headline,string project,string leftoverProject,string leftover,string generatedAt=null) {
        return "{\"date\":\""+date+"\",\"generated_at\":\""+(generatedAt??date+"T01:33:25Z")+"\",\"headline\":\""+headline+"\","
            +"\"projects\":["
            +"{\"project\":\""+project+"\",\"done\":[\"完成事项一\",\"完成事项二\"],\"pending\":[],\"user_action\":\"\"},"
            +"{\"project\":\""+leftoverProject+"\",\"done\":[],\"pending\":[\""+leftover+"\",\"另一件未完成事项\"],\"user_action\":\"请在终端重连后告知\"}"
            +"],\"notes\":\"证据偏薄。\",\"evidence\":{\"episodes\":4,\"agents\":3,\"linear_issues\":2,\"source\":\"orca+linear\",\"model\":\"gemini-4-hydrogen-medium\"}}";
    }
    static void BriefTests() {
        string directory=Path.Combine(folder,"briefs"); Directory.CreateDirectory(directory);
        string today=DateTime.Now.ToString("yyyy-MM-dd"),yesterday=DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
        File.WriteAllText(Path.Combine(directory,today+".today.json"),SampleBrief(today,"今日标题","今日项目","今日遗留项目","今日遗留问题"),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory,yesterday+".json"),SampleBrief(yesterday,"昨日标题","昨日项目","昨日遗留项目","昨日遗留问题"),new UTF8Encoding(false));
        var store=new DailyBriefStore(directory); store.Load();
        Check(store.Today!=null && store.Yesterday!=null && store.Days().Count==2,"today and yesterday briefs load from the local brief folder");
        Check(store.Today.Headline=="今日标题" && store.Today.Agents==3 && store.Today.LinearIssues==2 && store.Today.Generated!=null && store.Today.Projects.Count==2,"brief headline evidence and generation time parse");
        Check(store.Today.Projects[0].Project=="今日项目" && store.Today.Projects[0].Done.Count==2 && store.Today.Projects[0].Pending.Count==0,"done items parse per project");
        Check(store.Today.Projects[1].Pending.Count==2 && store.Today.Projects[1].UserAction=="请在终端重连后告知","pending items and user action parse per project");
        var board=new StackPanel(); var status=new TextBlock(); var count=new TextBlock();
        DailyBriefView.RenderSummary(board,status,count,store);
        string text=VisualText(board);
        Check(text.Contains("今日标题") && text.Contains("今日项目") && text.Contains("昨日标题") && text.Contains("昨日项目") && text.Contains("完成事项一"),"summary lists today and yesterday with finished items");
        Check(text.Contains("来自 3 个 Orca 会话 · 2 条 Linear"),"summary shows Orca and Linear evidence counts");
        Check(!text.Contains("今日遗留问题") && !text.Contains("另一件未完成事项") && !text.Contains("需要你做"),"summary hides pending items and user actions");
        Check(count.Text=="2 个项目","summary counts projects with finished items");
        var toggle=Find(board,"BriefToggle-summary-0") as Button; var body=Find(board,"BriefBody-summary-0") as FrameworkElement;
        Check(toggle!=null && body!=null && body.Visibility==Visibility.Visible,"summary items start expanded");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(body.Visibility==Visibility.Collapsed,"a project collapses to its name");
        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(body.Visibility==Visibility.Visible,"a project expands again");
        board=new StackPanel(); DailyBriefView.RenderIssues(board,status,count,store); text=VisualText(board);
        Check(text.Contains("今日遗留问题") && text.Contains("另一件未完成事项") && text.Contains("昨日遗留问题") && !text.Contains("今日项目") && !text.Contains("完成事项一"),"issues page lists only unfinished items");
        Check(text.Contains("需要你做：") && text.Contains("请在终端重连后告知"),"issues page shows what the user must do");
        Check(count.Text=="6 条待解决","issues page counts unfinished items and user actions");
        var legacy=DailyBriefReader.Parse("{\"date\":\"2026-10-01\",\"projects\":[{\"project\":\"旧格式\",\"progress\":\"旧进展一。旧进展二。\",\"status\":\"done\"},{\"project\":\"旧格式二\",\"progress\":\"旧未完成；\",\"status\":\"partial\"}]}");
        Check(legacy.Projects[0].Done.Count==2 && legacy.Projects[0].Pending.Count==0 && legacy.Projects[1].Pending.Count==1,"old brief progress maps to done or pending");
        var missing=new DailyBriefStore(Path.Combine(folder,"briefs-empty")); missing.Load();
        board=new StackPanel(); DailyBriefView.RenderSummary(board,status,count,missing);
        Check(missing.Days().Count==0 && VisualText(board).Contains("还没有每日总结") && !VisualText(board).Contains("Apocalypse") && count.Text=="0 个项目","missing briefs show a clean Orca+Linear empty state without Apocalypse");
    }
    static string BriefStubOrca(string arguments,DateTime todayLocal,DateTime yesterdayLocal) {
        long todayMs=new DateTimeOffset(todayLocal.Date.AddHours(10),TimeZoneInfo.Local.GetUtcOffset(todayLocal)).ToUnixTimeMilliseconds();
        long yesterdayMs=new DateTimeOffset(yesterdayLocal.Date.AddHours(15),TimeZoneInfo.Local.GetUtcOffset(yesterdayLocal)).ToUnixTimeMilliseconds();
        string todayIso=new DateTimeOffset(todayLocal.Date.AddHours(10),TimeZoneInfo.Local.GetUtcOffset(todayLocal)).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
        string yesterdayIso=new DateTimeOffset(yesterdayLocal.Date.AddHours(15),TimeZoneInfo.Local.GetUtcOffset(yesterdayLocal)).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
        if(arguments.StartsWith("worktree ps",StringComparison.Ordinal)) {
            return "{\"ok\":true,\"result\":{\"worktrees\":["
                +"{\"worktreeId\":\"repo::dn\",\"repo\":\"desktop-notes\",\"displayName\":\"main\",\"branch\":\"main\",\"workspaceStatus\":\"in-progress\",\"lastActivityAt\":"+todayMs+",\"linkedLinearIssue\":{\"identifier\":\"AOX-57\",\"title\":\"全面Orca化\"},\"agents\":[{\"paneKey\":\"structured-agent-session-sess1:leaf1\",\"state\":\"done\",\"agentType\":\"antigravity\",\"prompt\":\"完成 AOX-57\",\"lastAssistantMessage\":\"已完成 Orca 与 Gemini 切换\",\"updatedAt\":"+todayMs+",\"stateStartedAt\":"+todayMs+"}]}"
                +"]}}";
        }
        if(arguments.StartsWith("agent list",StringComparison.Ordinal)) {
            return "{\"ok\":true,\"result\":{\"agents\":["
                +"{\"orcaSessionId\":\"sess1\",\"kind\":\"chat\",\"agent\":\"antigravity\",\"state\":\"done\",\"worktreeId\":\"repo::dn\",\"workspace\":\"main\",\"repo\":\"desktop-notes\",\"paneKey\":\"structured-agent-session-sess1:leaf1\",\"title\":\"AOX-57 全面Orca化\",\"lastAssistantMessage\":\"已完成 Orca 与 Gemini 切换\",\"updatedAt\":"+todayMs+"},"
                +"{\"orcaSessionId\":\"sess2\",\"kind\":\"chat\",\"agent\":\"claude\",\"state\":\"done\",\"worktreeId\":\"repo::aq\",\"workspace\":\"main\",\"repo\":\"Agentic_AQ\",\"paneKey\":\"structured-agent-session-sess2:leaf2\",\"title\":\"AOX-52 分类器\",\"lastAssistantMessage\":\"昨日完成全量重筛\",\"updatedAt\":"+yesterdayMs+"}"
                +"]}}";
        }
        if(arguments.StartsWith("terminal list",StringComparison.Ordinal)) return "{\"ok\":true,\"result\":{\"terminals\":[]}}";
        if(arguments.StartsWith("agent read",StringComparison.Ordinal)) {
            bool isToday=arguments.Contains("sess1");
            return "{\"ok\":true,\"result\":{\"entries\":["
                +"{\"kind\":\"message\",\"role\":\"user\",\"text\":\""+(isToday?"把桌面便签改为 Orca + Gemini":"运行 AOX-52 新分类器")+"\"},"
                +"{\"kind\":\"message\",\"role\":\"assistant\",\"text\":\""+(isToday?"已脱离 Apocalypse，改为 Orca CLI + Linear + Gemini Hydrogen。":"已完成 26992 篇重筛并输出候选集。")+"\"}"
                +"]}}";
        }
        if(arguments.StartsWith("linear list-issues",StringComparison.Ordinal)) {
            if(arguments.Contains("--state started")) {
                return "{\"ok\":true,\"result\":{\"issues\":["
                    +"{\"id\":\"i57\",\"identifier\":\"AOX-57\",\"title\":\"全面Orca化+改为Neon驱动文字输出\",\"description\":\"改为 agy + gemini\",\"state\":{\"name\":\"In Progress\",\"type\":\"started\"},\"project\":{\"id\":\"p1\",\"name\":\"桌面便签\",\"color\":\"#5e6ad2\"},\"createdAt\":\""+todayIso+"\",\"updatedAt\":\""+todayIso+"\"}"
                    +"]}}";
            }
            return "{\"ok\":true,\"result\":{\"issues\":["
                +"{\"id\":\"i57\",\"identifier\":\"AOX-57\",\"title\":\"全面Orca化+改为Neon驱动文字输出\",\"description\":\"改为 agy + gemini\",\"state\":{\"name\":\"In Progress\",\"type\":\"started\"},\"project\":{\"id\":\"p1\",\"name\":\"桌面便签\",\"color\":\"#5e6ad2\"},\"createdAt\":\""+todayIso+"\",\"updatedAt\":\""+todayIso+"\"},"
                +"{\"id\":\"i52\",\"identifier\":\"AOX-52\",\"title\":\"新建 Jev 分类器\",\"description\":\"珠三角观测子数据库\",\"state\":{\"name\":\"Done\",\"type\":\"completed\"},\"project\":{\"id\":\"p2\",\"name\":\"大气化学数据库\",\"color\":\"#95a2b3\"},\"createdAt\":\""+yesterdayIso+"\",\"updatedAt\":\""+yesterdayIso+"\"}"
                +"]}}";
        }
        if(arguments.StartsWith("linear issue ",StringComparison.Ordinal)) {
            bool isToday=arguments.Contains("AOX-57");
            return "{\"ok\":true,\"result\":{\"comments\":[{\"body\":\""+(isToday?"已完成内核切换，待实测确认。":"全量重筛完成，保留 703 篇候选。")+"\",\"createdAt\":\""+(isToday?todayIso:yesterdayIso)+"\"}]}}";
        }
        return "{\"ok\":true,\"result\":{}}";
    }
    static void RunnerTests() {
        string root=Path.Combine(folder,"runner"); Directory.CreateDirectory(root);
        string directory=Path.Combine(root,"briefs");
        string config=Path.Combine(root,"brief.json");
        var store=new DailyBriefStore(directory); store.Load();
        Check(DailyBriefRunner.NeedsYesterday(null) && DailyBriefRunner.NeedsToday(null,DateTime.Now),"missing briefs need generation");

        var seenOrca=new List<string>();
        var seenAgyArgs=new List<string>();
        DateTime today=DateTime.Now, yesterday=today.AddDays(-1);
        OrcaCli.TestCommand=args=> { seenOrca.Add(args); return BriefStubOrca(args,today,yesterday); };
        AgyCli.TestCommand=(args,cwd)=> {
            seenAgyArgs.Add(args);
            return "Antigravity proxy enabled (127.0.0.1:7897)\n"
                +"{\"conversation_id\":\"conv-brief\",\"status\":\"SUCCESS\",\"response\":\"\",\"structured_output\":{"
                +"\"headline\":\"重新生成标题\",\"notes\":\"\","
                +"\"projects\":[{\"project\":\"桌面便签\",\"done\":[\"完成 Orca 与 Gemini 接入\"],\"pending\":[\"待确认最终效果\"],\"user_action\":\"请打开核对\"}]}}";
        };
        try {
            var runner=new DailyBriefRunner(store,config);
            runner.Generate(true,true); store.Load();
            Check(store.Today!=null && store.Yesterday!=null && store.Today.Headline=="重新生成标题" && store.Yesterday.Headline=="重新生成标题","brief runner regenerates yesterday and today through Orca+Linear+Agy");
            Check(store.Today.Source=="orca+linear" && store.Today.Model==AgyCli.DefaultModel && store.Today.Agents==1 && store.Today.LinearIssues==1,"generated brief records Orca+Linear evidence and Hydrogen model");
            Check(File.Exists(Path.Combine(directory,today.ToString("yyyy-MM-dd")+".today.md")) && File.Exists(Path.Combine(directory,yesterday.ToString("yyyy-MM-dd")+".md")),"brief runner writes markdown alongside json");
            Check(seenOrca.Any(c=>c.StartsWith("worktree ps")) && seenOrca.Any(c=>c.StartsWith("agent list")) && seenOrca.Any(c=>c.StartsWith("agent read")) && seenOrca.Any(c=>c.StartsWith("linear list-issues")) && seenOrca.Any(c=>c.StartsWith("linear issue ")),"brief runner gathers evidence from Orca CLI and Linear");
            Check(seenAgyArgs.Count==2 && seenAgyArgs.All(a=>a.Contains("--model "+AgyCli.DefaultModel) && a.Contains("--json-schema") && a.Contains("--disable-slash-commands")),"brief runner invokes agy with Hydrogen model and JSON schema");
            Check(!DailyBriefRunner.NeedsYesterday(store.Yesterday) && !DailyBriefRunner.NeedsToday(store.Today,DateTime.Now),"a fresh brief is not regenerated again");
            Check(DailyBriefRunner.NeedsToday(store.Today,DateTime.Now.AddHours(2)),"a brief older than an hour is regenerated");

            AgyCli.TestCommand=(args,cwd)=>"{\"status\":\"ERROR\",\"error\":\"quota exceeded\"}";
            string message=null; try { runner.Generate(false,true); } catch(Exception e) { message=e.Message; }
            Check(message!=null && message.Contains("quota exceeded"),"brief runner reports what agy said when it fails");

            int agyCalls=0;
            OrcaCli.TestCommand=args=> {
                if(args.StartsWith("worktree ps")) return "{\"ok\":true,\"result\":{\"worktrees\":[]}}";
                if(args.StartsWith("agent list")) return "{\"ok\":true,\"result\":{\"agents\":[]}}";
                if(args.StartsWith("terminal list")) return "{\"ok\":true,\"result\":{\"terminals\":[]}}";
                if(args.StartsWith("linear list-issues")) return "{\"ok\":true,\"result\":{\"issues\":[]}}";
                return "{\"ok\":true,\"result\":{}}";
            };
            AgyCli.TestCommand=(args,cwd)=> { agyCalls++; return "{}"; };
            var emptyStore=new DailyBriefStore(Path.Combine(root,"briefs-empty-run"));
            new DailyBriefRunner(emptyStore,config).Generate(false,true);
            emptyStore.Load();
            Check(agyCalls==0 && emptyStore.Today!=null && emptyStore.Today.Headline.Contains("没有找到"),"empty day skips agy call and writes empty brief");
        } finally {
            OrcaCli.TestCommand=null;
            AgyCli.TestCommand=null;
        }
    }
    static void LinearBoardTests() {
        string json="{\"data\":{\"viewer\":{\"id\":\"u\",\"name\":\"Zoey\"},\"projects\":{\"nodes\":[{\"id\":\"p1\",\"name\":\"桌面便签\",\"url\":\"https://linear.app/p1\",\"updatedAt\":\"2026-10-18T00:00:00.000Z\",\"color\":\"#5e6ad2\",\"status\":{\"name\":\"In Progress\",\"type\":\"started\"},\"content\":\"第一性原理\"},{\"id\":\"p2\",\"name\":\"空项目\",\"description\":\"不应出现的描述\",\"status\":{\"name\":\"Planned\",\"type\":\"planned\"}}]},\"issues\":{\"nodes\":[{\"id\":\"i1\",\"identifier\":\"AOX-2\",\"title\":\"继续做\",\"url\":\"https://linear.app/i1\",\"updatedAt\":\"2026-10-18T01:00:00.000Z\",\"priority\":2,\"state\":{\"name\":\"Todo\",\"type\":\"unstarted\"},\"project\":{\"id\":\"p1\",\"name\":\"桌面便签\"}},{\"id\":\"i2\",\"identifier\":\"AOX-9\",\"title\":\"游离事项\",\"url\":\"https://linear.app/i2\",\"updatedAt\":\"2026-10-17T01:00:00.000Z\",\"priority\":0,\"state\":{\"name\":\"Backlog\",\"type\":\"backlog\"},\"project\":null},{\"id\":\"i3\",\"identifier\":\"AOX-1\",\"title\":\"做完了\",\"state\":{\"name\":\"Done\",\"type\":\"completed\"},\"project\":{\"id\":\"p2\",\"name\":\"空项目\"}}]}}}";
        var snapshot=LinearApiClient.ParseResponse(json);
        Check(snapshot.Projects.Count==2 && snapshot.Issues.Count==3 && snapshot.Projects[0].Color=="#5e6ad2","Linear response keeps projects and issues");
        var groups=LinearIssueGroups.Build(snapshot);
        Check(groups.Count==2 && groups[0].Title=="桌面便签" && groups[0].Issues.Count==1 && groups[0].Issues[0].Identifier=="AOX-2","open issues stay under the project title");
        Check(groups[1].Unassigned && groups[1].Title=="无项目" && groups[1].Issues[0].Identifier=="AOX-9","issues without a project are listed");
        Check(groups.All(g=>g.Title!="空项目"),"project without open issues is omitted");
        var board=new StackPanel(); var status=new TextBlock(); var count=new TextBlock();
        LinearBoardView.Render(board,status,count,snapshot);
        string text=VisualText(board);
        Check(text.Contains("桌面便签") && text.Contains("AOX-2") && text.Contains("继续做") && text.Contains("无项目") && text.Contains("AOX-9"),"board lists open issues and unassigned issues");
        Check(!text.Contains("空项目") && !text.Contains("不应出现的描述") && !text.Contains("第一性原理") && !text.Contains("做完了") && !text.Contains("暂无 Linear 文档"),"project descriptions and finished issues are hidden");
        Check(count.Text=="1 个项目 · 2 条待办","count reports visible projects and open issues");
        var copied=new LinearIssueItem { Identifier="AOX-30",Title="复制Linear issue",Description="在每个 issue 旁边加一个复制键。",Url="https://linear.app/axzhang1216/issue/AOX-30/copy" };
        string prompt=LinearBoardView.CopyPrompt(copied);
        Check(prompt=="解决Linear上的issueAOX-30：https://linear.app/axzhang1216/issue/AOX-30/copy。内容如下：\n复制Linear issue\n在每个 issue 旁边加一个复制键。","copy prompt contains issue number link title and body");
        Check(LinearBoardView.CopyPrompt(new LinearIssueItem { Identifier="AOX-1",Url="https://linear.app/i" }).EndsWith("AOX-1：https://linear.app/i。内容如下：\n无标题"),"copy prompt falls back to an empty title");
        string orcaIssues="{\"ok\":true,\"result\":{\"issues\":[{\"id\":\"i57\",\"identifier\":\"AOX-57\",\"title\":\"全面Orca化\",\"description\":\"通过 Orca 读取\",\"url\":\"https://linear.app/i57\",\"updatedAt\":\"2026-12-02T03:50:00Z\",\"priority\":3,\"state\":{\"name\":\"In Progress\",\"type\":\"started\"},\"project\":{\"id\":\"p1\",\"name\":\"桌面便签\",\"color\":\"#5e6ad2\"}}]}}";
        string orcaProjects="{\"ok\":true,\"result\":{\"projects\":[{\"id\":\"p1\",\"name\":\"桌面便签\",\"url\":\"https://linear.app/p1\"}]}}";
        var orcaLinear=OrcaLinearClient.Parse(orcaIssues,orcaProjects);
        Check(orcaLinear.SourceLabel=="Orca" && orcaLinear.Projects.Count==1 && orcaLinear.Projects[0].Url=="https://linear.app/p1" && orcaLinear.Projects[0].Color=="#5e6ad2" && orcaLinear.Issues.Count==1 && orcaLinear.Issues[0].Identifier=="AOX-57","Orca Linear client merges projects and open issues");
    }
    static void UpdaterTests() {
        Check(!string.IsNullOrEmpty(Updater.CurrentVersion) && Updater.CurrentVersion.Split('.').Length>=2,"updater reports the build version");
        Check(Updater.IsNewer("v1.9.2","1.9.1") && !Updater.IsNewer("v1.9.1","1.9.1") && !Updater.IsNewer("v1.8.9","1.9.0"),"updater compares release versions");
        var info=Updater.ParseRelease("{\"tag_name\":\"v1.9.2\",\"assets\":[{\"name\":\"DesktopNotes-v1.9.2-SHA256.txt\",\"browser_download_url\":\"https://example/hash\"},{\"name\":\"DesktopNotes-v1.9.2-Windows.zip\",\"browser_download_url\":\"https://example/zip\"}]}");
        Check(info.Tag=="v1.9.2" && info.Version=="1.9.2" && info.DownloadUrl=="https://example/zip","updater picks the Windows zip asset");
        string error=null; try { Updater.ParseRelease("{\"tag_name\":\"v1.9.2\",\"assets\":[]}"); } catch(Exception e) { error=e.Message; }
        Check(error!=null && error.Contains("Windows"),"updater reports a release without a Windows zip");
    }
    static void StartupTests() {
        Check(StartupRegistration.FormatCommand(@"C:\Program Files\Desktop Notes\DesktopNotes.exe")=="\"C:\\Program Files\\Desktop Notes\\DesktopNotes.exe\"","startup command quotes executable paths with spaces");
        Check(StartupRegistration.ExtractExecutablePath("\"C:\\Apps\\Desktop Notes\\DesktopNotes.exe\" --minimized")==@"C:\Apps\Desktop Notes\DesktopNotes.exe","startup parser extracts quoted executable paths");
        Check(StartupRegistration.ExtractExecutablePath(@"C:\Apps\DesktopNotes.exe --flag")==@"C:\Apps\DesktopNotes.exe","startup parser extracts unquoted executable paths");
        string testKey=@"Software\ZoeyDesktopNotesTest-"+Guid.NewGuid().ToString("N");
        string exeA=Path.Combine(folder,"DesktopNotes.exe");
        string exeB=Path.Combine(folder,"other","DesktopNotes.exe");
        try {
            Check(!StartupRegistration.IsEnabled(exeA,testKey) && StartupRegistration.ReadRegisteredPath(testKey)==null,"startup registration starts disabled on a clean registry key");
            StartupRegistration.SetEnabled(true,exeA,testKey);
            Check(StartupRegistration.IsEnabled(exeA,testKey) && string.Equals(StartupRegistration.ReadRegisteredPath(testKey),Path.GetFullPath(exeA),StringComparison.OrdinalIgnoreCase),"enabling startup writes the quoted executable path to HKCU Run");
            Check(!StartupRegistration.IsEnabled(exeB,testKey),"startup status detects when the registry points to a different executable path");
            StartupRegistration.SetEnabled(true,exeB,testKey);
            Check(StartupRegistration.IsEnabled(exeB,testKey) && !StartupRegistration.IsEnabled(exeA,testKey),"re-enabling startup updates the registry entry to the active executable");
            StartupRegistration.SetEnabled(false,exeB,testKey);
            Check(!StartupRegistration.IsEnabled(exeB,testKey) && StartupRegistration.ReadRegisteredPath(testKey)==null,"disabling startup removes the registry value cleanly");
        } finally {
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testKey,false); } catch(Exception) { }
        }
    }
    static void MiniAgentDataTests() {
        var config=MiniAgentConfig.Default();
        Check(config.UsesAgy && config.Backend=="agy" && config.Model==AgyCli.DefaultModel && config.Folder=="MiniAgent","miniagent defaults use agy and Gemini Hydrogen");
        string file=MiniAgentStore.FileName(new DateTime(2026,10,22,15,30,0),"AOX-20: 记了什么？");
        Check(file.EndsWith(".md") && file.IndexOf(':')<0 && file.StartsWith("2026-10-22 15-30-00 "),"chat file name is safe and dated");
        var messages=new List<MiniAgentMessage> {
            new MiniAgentMessage { User=true,Text="AOX-20 之前记了什么？" },
            new MiniAgentMessage { Text="记在 `Notes/AOX.md:12`。另见 src/App.md:8。" }
        };
        string md=MiniAgentStore.Markdown("AOX-20 之前记了什么",DateTimeOffset.Parse("2026-10-22T15:30:00+08:00",CultureInfo.InvariantCulture),"session-1",AgyCli.DefaultModel,messages);
        Check(md.Contains("title: \"AOX-20 之前记了什么\"") && md.Contains("## 你") && md.Contains("## 助手") && md.Contains("`Notes/AOX.md:12`"),"chat markdown keeps one record per conversation");
        var paths=MiniAgentStore.Citations(messages[1].Text);
        Check(paths.Count==2 && paths.Contains("Notes/AOX.md:12") && paths.Contains("src/App.md:8"),"citations come from quoted and bare note paths");
        Check(MiniAgentStore.Citations("没有在笔记中找到依据").Count==0,"a not-found answer has no citations");
        Check(MiniAgentRunner.Quote("a b\"c")=="\"a b\\\"c\"","arguments quote spaces and quotes");
        string args=MiniAgentRunner.Arguments(config,null,"测试");
        Check(args.Contains("--model "+AgyCli.DefaultModel) && args.Contains("--output-format stream-json") && args.Contains("--dangerously-skip-permissions") && args.Contains("问题：测试"),"agy chat runs with Hydrogen model and stream-json");
        string followUp=MiniAgentRunner.Arguments(config,"conv-123","下一句");
        Check(followUp.Contains("--conversation conv-123"),"follow-up chat turn resumes the agy conversation");
        string vault=Path.Combine(folder,"miniagent-run-vault"); Directory.CreateDirectory(vault);
        config.Vault=vault;
        var steps=new List<string>();
        AgyCli.TestCommand=(a,cwd)=> "Antigravity proxy enabled (127.0.0.1:7897)\n"
            +"{\"event\":\"init\",\"conversation_id\":\"conv-abc\"}\n"
            +"{\"event\":\"step_update\",\"step_update\":{\"step_type\":\"tool\",\"state\":\"ACTIVE\",\"tool_name\":\"grep_search\"}}\n"
            +"{\"event\":\"step_update\",\"step_update\":{\"step_type\":\"tool\",\"state\":\"ACTIVE\",\"tool_name\":\"read_file\"}}\n"
            +"{\"event\":\"result\",\"result\":{\"conversation_id\":\"conv-abc\",\"status\":\"SUCCESS\",\"response\":\"找到了，见 `Notes/AOX.md:12`。\"}}";
        try {
            var run=MiniAgentRunner.Run(config,null,"测试",s=>steps.Add(s),null);
            Check(run.Error==null && run.ConversationId=="conv-abc" && run.ToolCalls==2 && run.Text.Contains("Notes/AOX.md:12") && steps.Contains("正在搜索笔记…") && steps.Contains("正在阅读笔记…"),"agy runner streams tool progress and returns answer with conversation id");
        } finally { AgyCli.TestCommand=null; }
        var piConfig=MiniAgentConfig.Default(); piConfig.Backend="pi"; piConfig.Provider="minimax"; piConfig.Model="MiniMax-M3.1-Flash"; piConfig.CliPath="cli.js";
        string piArgs=MiniAgentRunner.Arguments(piConfig,"00000000-0000-0000-0000-000000000000","测试");
        Check(!piConfig.UsesAgy && piArgs.Contains("--tools read,bash") && piArgs.Contains("--provider minimax"),"legacy Pi backend remains selectable via config");
    }
    static void StickyDataTests() {
        Check(StickyNoteStore.TitleFrom("#  今天做了什么 \n第二行")=="今天做了什么","sticky title comes from the first line without the heading mark");
        Check(StickyNoteStore.TitleFrom("   \n")=="便签" && StickyNoteStore.TitleFrom(null)=="便签","blank sticky text falls back to the default title");
        string longTitle=StickyNoteStore.TitleFrom(new string('长',60));
        Check(longTitle.Length==StickyNoteStore.MaxTitleLength+1 && longTitle.EndsWith("…"),"long sticky titles are truncated with an ellipsis");
        Check(StickyNoteStore.BodyFrom("# 标题\n第一行\n第二行","标题")=="第一行\n第二行","sticky body drops the repeated title line");
        Check(StickyNoteStore.FileName(new DateTimeOffset(2026,11,3,9,5,0,TimeSpan.Zero),"a:b/c")=="2026-11-03 0905 a-b-c.md","sticky file name is dated and safe");
        Check(StickyNoteStore.Tags("计划 #工作 括号（#生活）重复 #工作").SequenceEqual(new[]{"工作","生活"}),"tags are extracted in order and deduplicated");
        Check(StickyNoteStore.Normalize(" 怎么部署？ ")=="怎么部署" && StickyNoteStore.Normalize("ABC")==StickyNoteStore.Normalize("abc"),"question normalization ignores spacing punctuation and case");
        Check(StickyNoteStore.PlainText("# 标题\n**重点** `code` ![图](a.png)")=="标题\n重点 code [图片]","plain text strips markdown marks");
        var moment=new DateTimeOffset(2026,11,3,9,5,0,TimeSpan.Zero);
        string md=StickyNoteStore.Markdown(moment,"买菜清单","西红柿\n鸡蛋",new List<string>{"生活"},new List<string>{"a.png"});
        Check(md.Contains("title: \"2026-11-03 买菜清单\"") && md.Contains("created: "+moment.ToString("o",CultureInfo.InvariantCulture)) && md.Contains("  - 生活") && md.Contains("![图片 1](attachments/a.png)"),"sticky markdown keeps front matter tags and image links");
        string vault=Path.Combine(folder,"sticky-data-vault");
        var config=MiniAgentConfig.Default(); config.Vault=vault;
        Check(StickyNoteStore.Folder(config)==Path.Combine(vault,"便签"),"sticky notes live in the vault notes folder by default");
        config.NotesFolder=" 便签 ";
        Check(StickyNoteStore.Folder(config)==Path.Combine(vault,"便签"),"a padded folder name is trimmed");
        string path; StickyNoteStore.Save(config,"# 买菜清单\n西红柿 #生活\n鸡蛋",null,out path);
        var item=StickyNoteStore.Read(path);
        Check(Path.GetDirectoryName(path)==Path.Combine(vault,"便签"),"the note is saved under the vault folder");
        Check(item.Title.EndsWith("买菜清单") && item.Body=="西红柿 #生活\n鸡蛋" && item.Tags.Contains("生活"),"a saved note round trips with title body and tags");
        string second; StickyNoteStore.Save(config,"买菜清单",null,out second);
        Check(second!=path && File.Exists(second),"a second note in the same minute gets its own file");
        Check(StickyNoteStore.Recent(config,10).Count==2,"recent notes are listed");
        Directory.CreateDirectory(config.ChatFolder);
        File.WriteAllText(Path.Combine(config.ChatFolder,"chat.md"),"## 你\n怎么部署？\n## 助手\n先跑 build.ps1。\n## 你\n怎么部署?\n## 助手\n运行 build.ps1 即可。\n",new UTF8Encoding(false));
        var questions=StickyNoteStore.Questions(config,10);
        Check(questions.Count==1 && questions[0].Count==2 && questions[0].Answer=="运行 build.ps1 即可。","repeated chat questions collapse to one suggestion with the latest answer");
        Check(EdgeAutoHide.ShouldDock(0,0) && EdgeAutoHide.ShouldDock(8,0) && !EdgeAutoHide.ShouldDock(40,0) && !EdgeAutoHide.ShouldDock(-5,0),"edge docking triggers only near the work area top");
        Check(EdgeAutoHide.TuckedTop(0,700)==EdgeAutoHide.RevealStrip-700,"a tucked window leaves only the reveal strip");
    }
    static void StoreTests() {
        var store=new NotesStore(Path.Combine(folder,"storage","notes.json")); store.Load();
        Check(store.Data.Notes.Count==0,"fresh state is empty");
        string now=DateTimeOffset.UtcNow.ToString("o");
        store.Data.Notes.Add(new Note { Id=Guid.NewGuid().ToString(),Section="product",Title="中文与 Unicode",Content="项目现状\n第二行 café / 数据 Δ\n\t保留缩进",CreatedUtc=now,UpdatedUtc=now }); store.Save();
        var copy=new NotesStore(store.FilePath); copy.Load(); Check(copy.Data.Notes[0].Content==store.Data.Notes[0].Content,"UTF-8 and multiline round trip");
        copy.Data.Notes[0].Title="第二版"; copy.Save(); Check(NotesStore.Read(copy.FilePath+".bak").Notes[0].Title=="中文与 Unicode","previous valid state is backed up");
        File.WriteAllText(copy.FilePath,"broken json",new UTF8Encoding(false)); var recovered=new NotesStore(copy.FilePath); recovered.Load();
        Check(recovered.Data.Notes[0].Title=="中文与 Unicode" && Directory.GetFiles(Path.GetDirectoryName(copy.FilePath),"*.recovered-*.json").Length==1,"corrupt primary recovers with original preserved");
        File.Delete(copy.FilePath); var missing=new NotesStore(copy.FilePath); missing.Load(); Check(missing.Data.Notes.Count==1,"missing primary recovers from backup");
        string export=Path.Combine(folder,"export.json"); store.Data.Theme=Palette.Preset("夜色"); store.Export(export); var imported=NotesStore.Read(export); Check(imported.Notes[0].CreatedUtc==now && imported.Theme.Name=="夜色","export retains timestamps and theme");
        missing.Data.Notes[0].Title="恢复前内容"; missing.Save(); string before=missing.Restore(imported);
        Check(NotesStore.Read(before).Notes[0].Title=="恢复前内容" && missing.Data.Theme.Name=="夜色","import creates recovery backup before replacing data");
        string valid=NotesStore.Json(missing.Data); var duplicate=NotesStore.Read(export); duplicate.Notes.Add(duplicate.Notes[0]); bool rejected=false; try { missing.Restore(duplicate); } catch(InvalidDataException) { rejected=true; }
        Check(rejected && NotesStore.Json(missing.Data)==valid,"invalid duplicate import preserves active data");
        var bad=NotesStore.Read(export); bad.Schema="unknown"; rejected=false; try { NotesStore.Validate(bad); } catch(InvalidDataException) { rejected=true; } Check(rejected,"unknown backup schema rejected");
        Check(!NotesStore.ValidColor("#12345Z") && NotesStore.ValidColor("#aabbcc"),"custom hex colors validated");
        string malformed=Path.Combine(folder,"incomplete.json"); File.WriteAllText(malformed,"{}",Encoding.UTF8); rejected=false; try { NotesStore.Read(malformed); } catch(InvalidDataException) { rejected=true; } Check(rejected,"incomplete JSON is rejected before import");
    }
    static void SectionTests() {
        var store=new NotesStore(Path.Combine(folder,"migration","notes.json"));
        string now=DateTimeOffset.UtcNow.ToString("o"); store.Data.Theme=Palette.Preset("夜色"); store.Data.Theme.Product="#334455";
        store.Data.Notes.Add(new Note { Id=Guid.NewGuid().ToString(),Section="product",Title="迁移测试",Content="保留完整内容\n第二行",CreatedUtc=now,UpdatedUtc=now });
        var serializer=new JavaScriptSerializer(); var legacy=serializer.Deserialize<Dictionary<string,object>>(NotesStore.Json(store.Data)); legacy["Schema"]="desktop-notes.v1"; legacy.Remove("Sections");
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)); File.WriteAllText(store.FilePath,serializer.Serialize(legacy),new UTF8Encoding(false)); store.Load();
        Check(store.Data.Schema=="desktop-notes.v2" && store.Section("product").Color=="#334455" && store.Data.Notes[0].CreatedUtc==now && store.Data.Notes[0].Section=="product","v1 migration preserves note membership timestamps and custom section colors");
        Check(Directory.GetFiles(Path.GetDirectoryName(store.FilePath),"before-upgrade-v2-*.json").Length==1,"v1 migration preserves original file before write");
        Check(NotesStore.Read(store.FilePath+".bak").Notes[0].Content==store.Data.Notes[0].Content,"legacy backup remains importable");
        string snapshot=NotesStore.Json(store.Data); bool rejected=false; try { store.RemoveSection("product",null); } catch(InvalidOperationException) { rejected=true; } Check(rejected && NotesStore.Json(store.Data)==snapshot,"occupied section requires valid transfer target");
        store.RemoveSection("custom",null); store.RemoveSection("personal",null); rejected=false; try { store.RemoveSection("product","product"); } catch(InvalidOperationException) { rejected=true; } Check(rejected && store.Data.Notes[0].Section=="product","final occupied section cannot orphan its notes");
        for(int i=0;i<8;i++) store.AddSection("分区 "+i,"#6A7B8C"); store.MoveSection("product",8); store.Save(); var copy=NotesStore.Read(store.FilePath); Check(copy.Sections.Count==9 && copy.Sections[8].Id=="product","arbitrary section count and ordering round trip");
        copy.Notes[0].Section="unknown"; rejected=false; try { NotesStore.Validate(copy); } catch(InvalidDataException) { rejected=true; } Check(rejected,"orphan references rejected on import");
        var empty=new NotesStore(Path.Combine(folder,"empty-sections.json")); foreach(string id in empty.Data.Sections.Select(x=>x.Id).ToArray()) empty.RemoveSection(id,null); empty.Save(); Check(NotesStore.Read(empty.FilePath).Sections.Count==0,"all empty sections can be removed");
    }
    static void UiTests() {
        var store=new NotesStore(Path.Combine(folder,"ui","notes.json")); store.Load();
        var w=new NotesWindow(store) { ShowActivated=false,Left=-10000,Top=-10000 }; w.Show(); ShowWindow(new WindowInteropHelper(w).Handle,4); Pump();
        LinearIntegration.Attach(w,store); LinearIntegrationPolish.Attach(w); Pump();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var root=(Grid)typeof(NotesWindow).GetField("root",flags).GetValue(w);
        var board=(StackPanel)typeof(NotesWindow).GetField("board",flags).GetValue(w);
        CardFlip.Run(root,board,()=> { board.Children.Clear(); var marker=new TextBlock { Text="翻转后" }; AutomationProperties.SetAutomationId(marker,"FlipMarker"); board.Children.Add(marker); },true);
        Check(Find(w,"FlipMarker")!=null,"card flip swaps the page immediately");
        Check(Find(w,"CardFlipFront")!=null,"card flip keeps the outgoing face visible");
        Pump(500);
        Check(Find(w,"CardFlipFront")==null,"card flip removes the outgoing face");
        Check(((FrameworkElement)board.Parent).RenderTransform==null,"card flip restores the page transform");
        w.RenderBoard();
        var notesBtn=Find(w,"NotesSource") as Button; var linearBtn=Find(w,"LinearSource") as Button;
        Check(notesBtn!=null && notesBtn.Content is System.Windows.Shapes.Path,"notes button has a drawn icon");
        Check(linearBtn!=null && linearBtn.Content is System.Windows.Shapes.Path,"Linear button has a drawn icon");
        Check(((TextBlock)Find(w,"AppTitle")).Text=="便签","notes view title is 便签");
        Capture(w,"empty");
        board=(StackPanel)typeof(NotesWindow).GetField("board",flags).GetValue(w);
        var status=(TextBlock)typeof(NotesWindow).GetField("status",flags).GetValue(w);
        var count=(TextBlock)typeof(NotesWindow).GetField("count",flags).GetValue(w);
        var integration=w.Tag; var linearType=integration.GetType();
        linearType.GetField("linearMode",flags).SetValue(integration,true); linearType.GetMethod("SetModeButtons",flags).Invoke(integration,null);
        LinearBoardView.Render(board,status,count,LinearApiClient.ParseResponse("{\"data\":{\"viewer\":{\"name\":\"Zoey\"},\"projects\":{\"nodes\":[{\"id\":\"p1\",\"name\":\"桌面便签\",\"url\":\"https://linear.app/p1\",\"color\":\"#5e6ad2\",\"status\":{\"name\":\"In Progress\"}},{\"id\":\"p2\",\"name\":\"空项目\",\"description\":\"不应出现\",\"status\":{\"name\":\"Planned\"}}]},\"issues\":{\"nodes\":[{\"id\":\"i1\",\"identifier\":\"AOX-7\",\"title\":\"Linear UI 改进\",\"url\":\"https://linear.app/i1\",\"updatedAt\":\"2026-10-18T01:00:00.000Z\",\"state\":{\"name\":\"Todo\",\"type\":\"unstarted\"},\"project\":{\"id\":\"p1\",\"name\":\"桌面便签\"}},{\"id\":\"i2\",\"identifier\":\"AOX-9\",\"title\":\"没有项目的事项\",\"url\":\"https://linear.app/i2\",\"updatedAt\":\"2026-10-17T01:00:00.000Z\",\"state\":{\"name\":\"Backlog\",\"type\":\"backlog\"}}]}}}"));
        Check(((TextBlock)Find(w,"AppTitle")).Text=="待办","Linear view title is 待办");
        Check(Find(w,"LinearRefresh")==null && Find(w,"BriefRefresh")==null,"the page refresh buttons are gone");
        Capture(w,"linear-todo");
        string briefDirectory=Path.Combine(folder,"ui-runner","briefs"); Directory.CreateDirectory(briefDirectory);
        string briefDate=DateTime.Now.ToString("yyyy-MM-dd"),previousDate=DateTime.Now.AddDays(-1).ToString("yyyy-MM-dd");
        File.WriteAllText(Path.Combine(briefDirectory,briefDate+".today.json"),SampleBrief(briefDate,"今日标题","今日项目","今日遗留项目","今日遗留问题",DateTime.UtcNow.AddMinutes(-5).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(briefDirectory,previousDate+".json"),SampleBrief(previousDate,"昨日标题","昨日项目","昨日遗留项目","昨日遗留问题"),new UTF8Encoding(false));
        var uiBriefStore=new DailyBriefStore(briefDirectory);
        string uiConfig=Path.Combine(folder,"ui-runner","brief.json");
        DailyBriefIntegration.Attach(w,uiBriefStore,new DailyBriefRunner(uiBriefStore,uiConfig)); Pump();
        Check(Find(w,"SummarySource")!=null && Find(w,"IssuesSource")!=null,"brief pages appear in the toolbar");
        Click(w,"SummarySource"); Pump(450);
        Check((bool)linearType.GetField("linearMode",flags).GetValue(integration)==false,"opening a brief page leaves the Linear view");
        Check(((TextBlock)Find(w,"AppTitle")).Text=="总结" && Find(w,"BriefSummaryRoot")!=null,"summary page shows the daily brief");
        Check(VisualText(Find(w,"BriefSummaryRoot")).Contains("今日项目") && VisualText(Find(w,"BriefSummaryRoot")).Contains("今日标题") && VisualText(Find(w,"BriefSummaryRoot")).Contains("完成事项一"),"summary page lists finished items and headline");
        Check(!VisualText(Find(w,"BriefSummaryRoot")).Contains("今日遗留问题"),"summary page hides unfinished items");
        var briefToggle=Find(w,"BriefToggle-summary-0") as Button; var briefBody=Find(w,"BriefBody-summary-0") as FrameworkElement;
        Check(briefToggle!=null && briefBody!=null && briefBody.Visibility==Visibility.Visible,"summary items start expanded");
        briefToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(briefBody.Visibility==Visibility.Collapsed,"clicking a project collapses its items");
        briefToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Check(briefBody.Visibility==Visibility.Visible,"clicking a project expands its items again");
        Capture(w,"brief-summary");
        Click(w,"IssuesSource"); Pump(450);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="潜在问题" && Find(w,"BriefIssuesRoot")!=null && VisualText(Find(w,"BriefIssuesRoot")).Contains("今日遗留问题") && VisualText(Find(w,"BriefIssuesRoot")).Contains("需要你做：") && VisualText(Find(w,"BriefIssuesRoot")).Contains("请在终端重连后告知"),"issues page shows unfinished items and user actions");
        Check(!VisualText(Find(w,"BriefIssuesRoot")).Contains("完成事项一"),"issues page hides finished items");
        Capture(w,"brief-issues");
        Click(w,"NotesSource"); Pump(450);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="便签" && Find(w,"Add-product")!=null,"notes button returns from the brief pages");
        File.WriteAllText(Path.Combine(briefDirectory,briefDate+".today.json"),SampleBrief(briefDate,"今日标题","今日项目","今日遗留项目","今日遗留问题",previousDate+"T01:33:25Z"),new UTF8Encoding(false));
        DateTime uiToday=DateTime.Now, uiYesterday=uiToday.AddDays(-1);
        OrcaCli.TestCommand=args=>BriefStubOrca(args,uiToday,uiYesterday);
        AgyCli.TestCommand=(args,cwd)=>"{\"status\":\"SUCCESS\",\"structured_output\":{\"headline\":\"重新生成标题\",\"notes\":\"\",\"projects\":[{\"project\":\"今日项目\",\"done\":[\"完成事项一\"],\"pending\":[],\"user_action\":\"\"}]}}";
        try {
            Click(w,"SummarySource"); Pump(450);
            FrameworkElement summary=Find(w,"BriefSummaryRoot");
            for(int i=0;i<40 && (summary==null || !VisualText(summary).Contains("重新生成标题"));i++) { Pump(150); summary=Find(w,"BriefSummaryRoot"); }
            Check(summary!=null && VisualText(summary).Contains("重新生成标题"),"a stale brief is regenerated through Orca+Linear+Agy");
            Capture(w,"brief-regenerated");
        } finally {
            OrcaCli.TestCommand=null;
            AgyCli.TestCommand=null;
        }
        Click(w,"NotesSource"); Pump(450);
        long orcaNow=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        string switched=null;
        OrcaCli.TestCommand=arguments=> {
            if(arguments.StartsWith("terminal switch",StringComparison.Ordinal)) { switched=arguments; return "{\"ok\":true}"; }
            if(arguments.StartsWith("agent list",StringComparison.Ordinal)) return "{\"ok\":true,\"result\":{\"agents\":[]}}";
            return arguments.IndexOf("terminal",StringComparison.Ordinal)>=0?OrcaTerminals:OrcaWorktrees(orcaNow);
        };
        OrcaIntegration.Attach(w,store); Pump(350);
        Check(Find(w,"AgentsSource")!=null && Find(w,"AgentsRefresh")!=null,"the working page appears in the toolbar");
        Click(w,"AgentsSource"); Pump(500);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="工作中" && Find(w,"OrcaRoot")!=null,"the working page lists Orca agents");
        string orcaText=VisualText(Find(w,"OrcaRoot"));
        Check(orcaText.Contains("阅读 desktop-notes 项目结构与 UI") && orcaText.Contains("你 ") && orcaText.Contains("阅读 desktop-notes 项目结构") && orcaText.Contains("aox-13-daily-brief") && orcaText.Contains("WRFGCv3 improve"),"cards show the conversation title message and worktree");
        Check(orcaText.Contains("确认速率模型效果更好 | chem") && orcaText.Contains("chem_nne_project") && orcaText.Contains("已确认两组训练仍在运行") && orcaText.Contains("已完成 · 4 分钟"),"a finished session stays until it is opened");
        Check(((TextBlock)typeof(NotesWindow).GetField("count",flags).GetValue(w)).Text=="2 个工作中 · 1 个待查看","the footer counts working and unopened agents");
        Capture(w,"agents");
        Click(w,"OrcaCard-1"); Pump(500);
        Check(switched!=null && switched.Contains("term_b"),"clicking a session switches Orca to its terminal");
        Check(!VisualText(Find(w,"OrcaRoot")).Contains("chem_nne_project") && ((TextBlock)typeof(NotesWindow).GetField("count",flags).GetValue(w)).Text=="2 个智能体","an opened finished session leaves the page");
        Click(w,"AgentsRefresh"); Pump(400);
        Check(Find(w,"OrcaRoot")!=null && !VisualText(Find(w,"OrcaRoot")).Contains("chem_nne_project"),"an opened session stays hidden after refresh");
        Click(w,"NotesSource"); Pump(450);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="便签" && Find(w,"AgentsRefresh").Visibility==Visibility.Collapsed,"notes returns from the working page");
        linearType.GetField("linearMode",flags).SetValue(integration,false); linearType.GetMethod("SetModeButtons",flags).Invoke(integration,null); w.RenderBoard();
        foreach(string section in new[]{"product","custom","personal"}) Check(Find(w,"Add-"+section)!=null,"add control for "+section);
        Click(w,"Add-product"); Input(w,"TitleInput","示例 · 标品项目"); Input(w,"ContentInput","现状：核心流程已完成。\n下一步：核对范围与验收清单。\n待确认：发布安排。"); Pump(750);
        Check(NotesStore.Read(store.FilePath).Notes.Count==1,"editor autosaves before Done"); string original=store.Data.Notes[0].CreatedUtc; string noteId=store.Data.Notes[0].Id; Click(w,"EditorDone");
        Click(w,"Add-custom"); Input(w,"TitleInput","示例 · 客户交付"); Input(w,"ContentInput","周五前整理反馈与修改清单。\n下次沟通：确认交付范围。"); Click(w,"EditorDone");
        Click(w,"Add-personal"); Input(w,"TitleInput","示例 · 留一点时间给自己"); Input(w,"ContentInput","取快递，买花。\n晚上读完手边那一章。"); Click(w,"EditorDone");
        Check(store.Data.Notes.Select(n=>n.Section).Distinct().Count()==3,"all three sections accept title and content"); Capture(w,"preview-light");
        Click(w,"Edit-"+noteId); Input(w,"ContentInput",store.Data.Notes[0].Content+"\n补充：保留这条便签的创建时间。"); Pump(700); Capture(w,"editor"); Click(w,"EditorDone");
        Check(store.Data.Notes[0].CreatedUtc==original && NotesStore.Time(store.Data.Notes[0].UpdatedUtc)>NotesStore.Time(original),"editing preserves creation and updates modification time");
        Click(w,"Add-personal"); Click(w,"EditorDone"); Check(store.Data.Notes.Count==3,"empty draft creates no blank record");
        Click(w,"Pin"); Pump(150); Check(w.Topmost && store.Data.Window.Topmost,"pin preference saves");
        Click(w,"Settings"); Click(w,"Theme-夜色"); Capture(w,"settings-dark"); Click(w,"SettingsDone"); Capture(w,"preview-dark");
        Check(store.Data.Theme.Name=="夜色","preset applies and persists");
        Click(w,"Settings"); Input(w,"Color-Background","invalid"); Click(w,"SettingsDone"); Check(Find(w,"SettingsDone")!=null && store.Data.Theme.Background=="#232629","invalid custom color keeps settings open and preserves color");
        Input(w,"Color-Background","#F1F3EE"); Input(w,"Color-Text","#29322A"); Click(w,"ManageSections"); Input(w,"SectionColor-product","#617358"); Input(w,"SectionColor-custom","#A57655"); Input(w,"SectionColor-personal","#657F99"); Click(w,"SectionsDone"); Click(w,"SettingsDone");
        Check(store.Data.Theme.Name=="自定义" && store.Section("personal").Color=="#657F99","all custom palette fields save");
        string startupUiKey=@"Software\ZoeyDesktopNotesUiTest-"+Guid.NewGuid().ToString("N");
        string prevStartupKey=StartupRegistration.ActiveSubKey, prevStartupExe=StartupRegistration.ActiveExecutable;
        StartupRegistration.ActiveSubKey=startupUiKey;
        StartupRegistration.ActiveExecutable=Path.Combine(folder,"DesktopNotes.exe");
        try {
            Click(w,"Settings");
            Check(Find(w,"CheckUpdate")!=null,"settings offers a manual update check");
            var startupBtn=Find(w,"StartupToggle") as Button;
            Check(startupBtn!=null && (startupBtn.Content as string)=="未开启","settings shows launch-on-startup as off initially");
            Click(w,"StartupToggle");
            Check((startupBtn.Content as string)=="已开启" && StartupRegistration.IsEnabled(),"toggling launch-on-startup enables the Windows registry entry");
            Click(w,"SettingsDone");
            Click(w,"Settings");
            startupBtn=Find(w,"StartupToggle") as Button;
            Check(startupBtn!=null && (startupBtn.Content as string)=="已开启","reopening settings keeps launch-on-startup in sync with the registry");
            Click(w,"SettingsDone");
            StartupRegistration.SetEnabled(false);
            Click(w,"Settings");
            startupBtn=Find(w,"StartupToggle") as Button;
            Check(startupBtn!=null && (startupBtn.Content as string)=="未开启","external registry changes are reflected when opening settings");
            Click(w,"SettingsDone");
        } finally {
            StartupRegistration.ActiveSubKey=prevStartupKey;
            StartupRegistration.ActiveExecutable=prevStartupExe;
            try { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(startupUiKey,false); } catch(Exception) { }
        }
        Click(w,"Settings"); Click(w,"ManageSections"); Input(w,"SectionName-product","工作"); Click(w,"SectionsDone"); Click(w,"SettingsDone");
        Check(store.Section("product").Name=="工作" && store.Data.Notes[0].Section=="product" && store.Data.Notes[0].CreatedUtc==original,"rename preserves note identity membership and creation time");
        Click(w,"Settings"); Click(w,"ManageSections"); Click(w,"AddSection"); string addedId=store.Data.Sections.Last().Id; Input(w,"SectionName-"+addedId,"阅读计划"); Input(w,"SectionColor-"+addedId,"#807299"); Click(w,"SectionUp-"+addedId);
        Check(store.Data.Sections.Count==4 && store.Data.Sections[2].Id==addedId && store.Section(addedId).Name=="阅读计划" && store.Section(addedId).Color=="#807299","section creation rename color and reorder through UI");
        Capture(w,"sections");
        Note moved=store.Data.Notes.First(n=>n.Section=="custom"); string movedCreated=moved.CreatedUtc,movedUpdated=moved.UpdatedUtc,movedBody=moved.Content;
        Click(w,"DeleteSection-custom"); ((ComboBox)Find(w,"SectionDestination")).SelectedItem=store.Section(addedId); Click(w,"ConfirmSectionDelete");
        Check(store.Data.Sections.Count==3 && moved.Section==addedId && moved.CreatedUtc==movedCreated && moved.UpdatedUtc==movedUpdated && moved.Content==movedBody,"deleting occupied section transfers notes with original content and timestamps");
        Check(Directory.GetFiles(Path.GetDirectoryName(store.FilePath),"before-section-delete-*.json").Length==1,"section deletion saves recovery backup");
        Click(w,"DeleteSection-personal"); Click(w,"CancelSectionDelete"); Check(store.Data.Sections.Count==3,"cancel section deletion preserves state");
        Click(w,"SectionsDone"); Click(w,"SettingsDone"); Capture(w,"custom-sections");
        w.Width=340; w.Height=480; Pump(); Capture(w,"narrow"); Check(w.ActualWidth==340 && Find(w,"Add-personal")!=null,"minimum-width window retains every section");
        Click(w,"Add-product"); Input(w,"TitleInput","长内容检查"); Input(w,"ContentInput",string.Join("\n",Enumerable.Repeat("完整保留所有输入内容，支持滚动、展开与编辑。",30))); Click(w,"EditorDone"); string longId=store.Data.Notes.First(n=>n.Title=="长内容检查").Id; Check(Find(w,"Expand-"+longId)!=null,"long note exposes expand control"); Click(w,"Expand-"+longId);
        Check(store.Data.Notes.First(n=>n.Id==longId).Content.Split('\n').Length==30,"long body is stored without truncation");
        w.Width=470; w.Height=760; w.Left=110; w.Top=80; Pump(700); w.Close();
        var reopened=new NotesStore(store.FilePath); reopened.Load(); var next=new NotesWindow(reopened) { ShowActivated=false };
        Check(next.Width==470 && next.Height==760 && next.Left==110 && next.Top==80 && next.Topmost,"window size position and pin survive restart");
        Check(reopened.Data.Notes.Count==4 && reopened.Data.Theme.Name=="自定义" && reopened.Data.Notes[0].CreatedUtc==original,"notes palette and timestamps survive restart"); Check(reopened.Section("product").Name=="工作" && reopened.Data.Sections[1].Id==addedId,"section names colors and order survive restart"); next.Left=-10000; next.Top=-10000; next.Show(); Pump(); next.Close();
    }
    static string OrcaWorktrees(long now,string stateA="working",string stateC="working") {
        return "{\"ok\":true,\"result\":{\"worktrees\":["
            +"{\"id\":\"repo::a\",\"repo\":\"desktop-notes\",\"displayName\":\"aox-13-daily-brief\",\"unread\":true,\"agents\":[{\"paneKey\":\"tab1:leaf1\",\"state\":\""+stateA+"\",\"agentType\":\"claude\",\"prompt\":\"阅读 desktop-notes 项目结构\",\"lastAssistantMessage\":null,\"updatedAt\":"+now+",\"stateStartedAt\":"+(now-60000)+"}]},"
            +"{\"id\":\"repo::b\",\"repo\":\"chem\",\"displayName\":\"chem_nne_project\",\"unread\":false,\"agents\":[{\"paneKey\":\"tab2:leaf2\",\"state\":\"done\",\"agentType\":\"codex\",\"prompt\":\"确认速率\",\"lastAssistantMessage\":\"已确认两组训练仍在运行\",\"updatedAt\":"+now+",\"stateStartedAt\":"+(now-240000)+"}]},"
            +"{\"id\":\"repo::c\",\"repo\":\"WRFGCv3 improve\",\"displayName\":\"WRFGCv3 improve\",\"unread\":false,\"agents\":[{\"paneKey\":\"tab3:leaf3\",\"state\":\""+stateC+"\",\"agentType\":\"codex\",\"prompt\":\"恢复了，试试\",\"lastAssistantMessage\":null,\"updatedAt\":"+now+",\"stateStartedAt\":"+(now-3600000)+"}]}"
            +"]}}";
    }
    const string OrcaTerminals="{\"ok\":true,\"result\":{\"terminals\":[{\"handle\":\"term_a\",\"tabId\":\"tab1\",\"leafId\":\"leaf1\",\"worktreeId\":\"repo::a\",\"title\":\"阅读 desktop-notes 项目结构与 UI\",\"agentIdentity\":\"claude\"},{\"handle\":\"term_b\",\"tabId\":\"tab2\",\"leafId\":\"leaf2\",\"worktreeId\":\"repo::b\",\"title\":\"确认速率模型效果更好 | chem\",\"agentIdentity\":\"codex\"},{\"handle\":\"term_9\",\"tabId\":\"tab9\",\"leafId\":\"leaf9\",\"worktreeId\":\"repo::c\",\"title\":\"别的标签页\",\"agentIdentity\":\"codex\"}]}}";
    static void OrcaDataTests() {
        long now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var snapshot=OrcaSnapshot.Parse(OrcaWorktrees(now),OrcaTerminals);
        Check(snapshot.Agents.Count==3,"Orca worktree ps lists every agent");
        var seen=new OrcaSeenStore(Path.Combine(folder,"orca-seen","notes.json"));
        var visible=snapshot.Visible(seen);
        Check(visible.Count==3 && visible[0].PaneKey=="tab1:leaf1" && visible[1].PaneKey=="tab2:leaf2" && visible[2].PaneKey=="tab3:leaf3","working and unopened finished sessions are listed newest first");
        Check(visible[0].Title=="阅读 desktop-notes 项目结构与 UI" && visible[0].TerminalHandle=="term_a","the terminal tab title and handle name the conversation");
        Check(visible[2].Title=="WRFGCv3 improve" && visible[2].ConversationName==null && visible[2].TerminalHandle==null,"a missing terminal title falls back to the worktree name");
        Check(visible[1].Title=="确认速率模型效果更好 | chem" && visible[1].TerminalHandle=="term_b" && visible[1].State=="done","a finished session keeps its terminal for opening");
        Check(visible[0].Prompt=="阅读 desktop-notes 项目结构" && visible[0].Unread && visible[0].AgentName=="Claude","messages unread flag and agent name parse");
        Check(OrcaSnapshot.Elapsed(now-30000,DateTimeOffset.FromUnixTimeMilliseconds(now))=="刚刚" && OrcaSnapshot.Elapsed(now-60000,DateTimeOffset.FromUnixTimeMilliseconds(now))=="1 分钟" && OrcaSnapshot.Elapsed(now-3600000,DateTimeOffset.FromUnixTimeMilliseconds(now))=="1 小时" && OrcaSnapshot.Elapsed(now-18*3600000,DateTimeOffset.FromUnixTimeMilliseconds(now))=="18 小时","elapsed time reads like the Orca card");

        var watcher=new OrcaAgentWatcher();
        Check(watcher.Observe(snapshot).Count==0,"the first poll only seeds the watcher");
        var done=OrcaSnapshot.Parse(OrcaWorktrees(now,"done"),OrcaTerminals);
        var finished=watcher.Observe(done);
        Check(finished.Count==1 && finished[0].PaneKey=="tab1:leaf1","an agent leaving working shakes once");
        Check(watcher.Observe(done).Count==0,"a completed agent does not shake again");
        var waiting=OrcaSnapshot.Parse(OrcaWorktrees(now,"done","waiting"),OrcaTerminals);
        finished=watcher.Observe(waiting);
        Check(finished.Count==1 && finished[0].PaneKey=="tab3:leaf3","waiting for the user also counts as finished");

        var board=new StackPanel(); var status=new TextBlock(); var count=new TextBlock();
        OrcaBoardView.Render(board,status,count,snapshot,null,seen,null);
        string text=VisualText(board);
        Check(text.Contains("阅读 desktop-notes 项目结构与 UI") && text.Contains("阅读 desktop-notes 项目结构") && text.Contains("你 ") && text.Contains("WRFGCv3 improve") && text.Contains("1 小时"),"the board renders title messages worktree and elapsed time");
        Check(text.Contains("确认速率模型效果更好 | chem") && text.Contains("chem_nne_project") && text.Contains("已确认两组训练仍在运行") && text.Contains("已完成 · 4 分钟"),"a finished session stays until it is opened");
        Check(count.Text=="2 个工作中 · 1 个待查看","the footer counts working and unopened agents");
        var chem=visible[1];
        seen.MarkSeen(chem);
        var reloaded=new OrcaSeenStore(Path.Combine(folder,"orca-seen","notes.json"));
        Check(!reloaded.Unseen(chem),"opening a finished session is remembered on disk");
        OrcaBoardView.Render(board,status,count,snapshot,null,reloaded,null);
        Check(!VisualText(board).Contains("chem_nne_project") && count.Text=="2 个智能体","an opened finished session leaves the board");
        chem.StateStartedAt+=60000;
        Check(reloaded.Unseen(chem),"a new turn on the same session shows again");

        string chatWorktrees="{\"ok\":true,\"result\":{\"worktrees\":[{\"worktreeId\":\"repo::dn\",\"repo\":\"desktop-notes\",\"displayName\":\"main\",\"unread\":false,\"agents\":[{\"paneKey\":\"structured-agent-session-abc:leaf\",\"state\":\"working\",\"agentType\":\"antigravity\",\"prompt\":\"AOX-57\",\"lastAssistantMessage\":null,\"updatedAt\":"+now+",\"stateStartedAt\":"+now+"}]}]}}";
        string chatList="{\"ok\":true,\"result\":{\"agents\":[{\"orcaSessionId\":\"abc\",\"kind\":\"chat\",\"agent\":\"antigravity\",\"state\":\"working\",\"worktreeId\":\"repo::dn\",\"workspace\":\"main\",\"repo\":\"desktop-notes\",\"paneKey\":\"structured-agent-session-abc:leaf\",\"title\":\"AOX-57 全面Orca化\",\"lastAssistantMessage\":\"正在切换\",\"updatedAt\":"+now+"}]}}";
        var chatSnap=OrcaSnapshot.Parse(chatWorktrees,"{\"ok\":true,\"result\":{\"terminals\":[]}}",chatList);
        Check(chatSnap.Agents.Count==1 && chatSnap.Agents[0].Title=="AOX-57 全面Orca化" && chatSnap.Agents[0].OrcaSessionId=="abc" && chatSnap.Agents[0].Kind=="chat" && chatSnap.Agents[0].AgentName=="Antigravity","structured chat agents resolve title session id and Antigravity label from agent list");
    }
    static bool MenuHasItem(IntPtr menu,int id) {
        int count=GetMenuItemCount(menu);
        for(int i=0;i<count;i++) if(GetMenuItemID(menu,i)==id) return true;
        return false;
    }
    static void MiniAgentUiTests() {
        var store=new NotesStore(Path.Combine(folder,"miniagent-ui","notes.json")); store.Load();
        var w=new NotesWindow(store) { ShowActivated=false,Left=-10000,Top=-10000 }; w.Show(); ShowWindow(new WindowInteropHelper(w).Handle,4); Pump();
        LinearIntegration.Attach(w,store); DailyBriefIntegration.Attach(w,new DailyBriefStore(Path.Combine(folder,"miniagent-ui","briefs")),null);
        var config=MiniAgentConfig.Default(); config.Vault=Path.Combine(folder,"miniagent-vault"); Directory.CreateDirectory(config.Vault);
        config.Folder="MiniAgent"; config.SessionDir=Path.Combine(folder,"miniagent-sessions"); config.NodePath=null; config.CliPath=null;
        MiniAgentChat.Attach(w,store,config); Pump();
        Check(((TextBlock)Find(w,"AppTitle")).Text=="聊天","notes tab becomes the chat view");
        Check(Find(w,"ChatInput")!=null && Find(w,"ChatSend")!=null && Find(w,"ChatEmpty")!=null,"chat shows a clean empty state and composer");
        Check(((Button)Find(w,"NotesSource")).ToolTip as string=="聊天","the notes toolbar button is renamed to chat");
        Click(w,"SummarySource"); Pump(450);
        Check(w.ChatComposerHost.Visibility==Visibility.Collapsed,"leaving chat hides the composer");
        Click(w,"NotesSource"); Pump(450);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="聊天" && w.ChatComposerHost.Visibility==Visibility.Visible,"returning to chat restores the composer");
        w.Close(); Pump(200); w.Close(); Pump(200);
    }
    static void StickyUiTests() {
        var store=new NotesStore(Path.Combine(folder,"sticky-ui","notes.json")); store.Load();
        var w=new NotesWindow(store) { ShowActivated=false,Left=-10000,Top=-10000 }; w.Show(); ShowWindow(new WindowInteropHelper(w).Handle,4); Pump();
        LinearIntegration.Attach(w,store); LinearIntegrationPolish.Attach(w);
        var config=MiniAgentConfig.Default(); config.Vault=Path.Combine(folder,"sticky-ui-vault"); Directory.CreateDirectory(config.Vault);
        config.SessionDir=Path.Combine(folder,"sticky-ui-sessions"); config.NodePath=null; config.CliPath=null;
        Directory.CreateDirectory(config.ChatFolder);
        File.WriteAllText(Path.Combine(config.ChatFolder,"chat.md"),"## 你\n怎么部署？\n## 助手\n先跑 build.ps1。\n",new UTF8Encoding(false));
        MiniAgentChat.Attach(w,store,config); StickyNotesPage.Attach(w,store,config); Pump();
        Check(Find(w,"StickySource")!=null,"sticky notes button joins the toolbar");
        Click(w,"StickySource"); Pump(450);
        Check(((TextBlock)Find(w,"AppTitle")).Text=="便签","the sticky button opens the sticky page");
        Check(Find(w,"StickyInput")!=null && Find(w,"StickySend")!=null && !Find(w,"StickySend").IsEnabled,"sticky page shows an empty composer with a disabled send");
        Check(Find(w,"StickyQuestion-0")!=null,"frequently asked questions appear as clickable suggestions");
        Click(w,"StickyQuestion-0"); Pump();
        Check(VisualText(w).Contains("先跑 build.ps1。"),"clicking a question shows its saved answer");
        Click(w,"StickyQuestion-0");
        Check(!VisualText(w).Contains("先跑 build.ps1。"),"clicking the same question again collapses its answer");
        Click(w,"StickyQuestion-0");
        Check(VisualText(w).Contains("先跑 build.ps1。"),"a collapsed question can be expanded again");
        Input(w,"StickyInput","# 买菜清单\n西红柿 #生活");
        Check(Find(w,"StickySend").IsEnabled,"typing enables send");
        Click(w,"StickySend"); Pump(200);
        var saved=Directory.GetFiles(StickyNoteStore.Folder(config),"*.md");
        Check(saved.Length==1 && StickyNoteStore.Read(saved[0]).Tags.Contains("生活"),"sending saves a tagged note under the vault");
        Check(VisualText(w).Contains("已保存到 Obsidian/便签"),"the status confirms where the note was saved");
        Check(Find(w,"StickyRecent-0")!=null && !VisualText(w).Contains("西红柿"),"a newly saved note appears as a collapsed recent title");
        Click(w,"StickyQuestion-0");
        Check(VisualText(w).Contains("先跑 build.ps1。"),"saving a note resets the previous question selection");
        Click(w,"StickyRecent-0");
        Check(VisualText(w).Contains("西红柿") && !VisualText(w).Contains("先跑 build.ps1。"),"clicking a recent note opens its body and replaces the previous answer");
        Click(w,"StickyRecent-0");
        Check(!VisualText(w).Contains("西红柿"),"clicking the same recent note again collapses its body");
        Click(w,"StickyTag-0");
        Check(VisualText(w).Contains("西红柿"),"clicking a recent tag opens its notes");
        Click(w,"StickyTag-0");
        Check(!VisualText(w).Contains("西红柿"),"clicking the same recent tag again collapses its notes");
        Click(w,"StickyTag-0"); Click(w,"StickyResultClose"); Click(w,"StickyTag-0");
        Check(VisualText(w).Contains("西红柿"),"the close button resets the tag toggle for reopening");
        Click(w,"StickyRecent-0"); Click(w,"StickyClear"); Click(w,"StickyRecent-0");
        Check(VisualText(w).Contains("西红柿"),"clearing the composer resets the note toggle for reopening");
        Input(w,"StickyInput","无标签便签\n无标签正文"); Click(w,"StickySend");
        Check(VisualText(Find(w,"StickyRecent-0")).Contains("无标签便签"),"recent notes include newly saved notes without tags");
        Click(w,"StickyRecent-0");
        Check(VisualText(w).Contains("无标签正文"),"an untagged recent note expands on click");
        Click(w,"StickyRecent-0");
        Check(!VisualText(w).Contains("无标签正文"),"an untagged recent note collapses on a second click");
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var edge=(EdgeAutoHide)typeof(NotesWindow).GetField("edge",flags).GetValue(w);
        double workTop=SystemParameters.WorkArea.Top;
        w.Top=workTop; Pump(120);
        Check(edge.IsDocked && Math.Abs(w.Top-workTop)<0.5,"moving to the screen top docks the window");
        edge.HideEdge(); Pump(400);
        Check(edge.IsHidden && w.Top<workTop,"hiding tucks the window above the screen edge");
        edge.RevealEdge(); Pump(230);
        Check(!edge.IsHidden && Math.Abs(w.Top-workTop)<1.5,"revealing slides the window back to the top");
        w.Top=workTop+200; Pump(120);
        Check(!edge.IsDocked,"moving away from the top undocks the window");
        Check(edge.SnapDragTop(workTop-40)==workTop && edge.SnapDragTop(workTop+5)==workTop && edge.SnapDragTop(workTop+200)==workTop+200,"dragging near or above the top snaps to the dock line");
        w.Top=workTop; Pump(120);
        edge.HideEdge(); Pump(400);
        Check(edge.IsHidden,"the docked window tucks again");
        w.Top=workTop+200; Pump(150);
        Check(!edge.IsHidden && !edge.IsDocked && w.Top>=workTop,"undocking a tucked window brings it back on screen");
        w.Close(); Pump(200); w.Close(); Pump(200);
    }
    static void EdgeHoverTests() {
        System.Drawing.Point savedCursor; GetCursorPos(out savedCursor);
        var input=new TextBox { Text="hover test" };
        var w=new Window { Width=320,Height=300,WindowStyle=WindowStyle.None,Topmost=true,ShowActivated=false,Content=input };
        var edge=new EdgeAutoHide(w,new Placement()); edge.Attach();
        try {
            w.Show(); Pump();
            var screen=System.Windows.Forms.Screen.AllScreens.OrderBy(s=>s.Bounds.Top).First().WorkingArea;
            var source=PresentationSource.FromVisual(w);
            Point origin=source.CompositionTarget.TransformFromDevice.Transform(new Point(screen.Left+40,screen.Top));
            w.Top=origin.Y+80; w.Left=origin.X; Pump();
            SetCursorPos(screen.Right-20,screen.Bottom-40);
            w.Top=origin.Y; Pump(500);
            Check(edge.IsDocked && edge.IsHidden && !edge.IsSliding,"leaving the docked window automatically tucks it within half a second");
            double dockTop=edge.DockedTop;
            Point strip=new Point(w.PointToScreen(new Point(100,0)).X,screen.Top+2);
            IntPtr foreground=GetForegroundWindow();
            var timer=Stopwatch.StartNew();
            SetCursorPos((int)strip.X,(int)strip.Y);
            while((edge.IsHidden || edge.IsSliding) && timer.ElapsedMilliseconds<600) Pump(20);
            Check(!edge.IsHidden && !edge.IsSliding,"hovering the native edge strip reveals without clicking");
            Check(GetForegroundWindow()==foreground,"hover reveal preserves the current application's keyboard focus");
            Check(Math.Abs(w.Top-dockTop)<1 && Math.Abs(edge.DockedTop-dockTop)<1,"hover reveal keeps the original monitor anchor");
            w.Activate(); input.Focus(); Pump(40);
            Check(w.IsKeyboardFocusWithin,"hover regression has keyboard focus inside the window");
            SetCursorPos(screen.Right-20,screen.Bottom-40); timer.Restart();
            while((!edge.IsHidden || edge.IsSliding) && timer.ElapsedMilliseconds<650) Pump(20);
            Check(edge.IsHidden && !edge.IsSliding,"keyboard focus does not block automatic mouse-leave hiding");
            edge.RevealEdge(); Pump(40);
            edge.HideEdge();
            Check(edge.IsSliding && edge.IsHidden,"leaving during reveal reverses the animation immediately");
            Pump(220);
            edge.RevealEdge(); Pump(40);
            edge.HideEdge(); Pump(40);
            edge.RevealEdge();
            Check(edge.IsSliding && !edge.IsHidden,"returning during hide reverses from the current position");
        } finally { w.Close(); SetCursorPos(savedCursor.X,savedCursor.Y); }
    }
    static void CloseToTaskbarTests() {
        var store=new NotesStore(Path.Combine(folder,"close","notes.json")); store.Load();
        var w=new NotesWindow(store) { ShowActivated=false,Left=-10000,Top=-10000 }; w.Show(); ShowWindow(new WindowInteropHelper(w).Handle,4); Pump();
        w.Close(); Pump();
        Check(w.IsVisible && w.WindowState==WindowState.Minimized,"close minimizes to taskbar instead of exiting");
        Check(File.Exists(store.FilePath),"close still saves the notes before minimizing");
        var menu=GetSystemMenu(new WindowInteropHelper(w).Handle,false);
        Check(menu!=IntPtr.Zero && MenuHasItem(menu,0x1120),"taskbar context menu offers an exit command");
        w.Close(); Pump(200);
        Check(!w.IsVisible && !w.IsLoaded,"closing again while minimized exits the app");
    }
    static string Http(string method,string url,string body,out int code) {
        var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
        req.Method=method; req.Timeout=4000;
        if(body!=null) {
            byte[] bytes=Encoding.UTF8.GetBytes(body);
            req.ContentType="application/json"; req.ContentLength=bytes.Length;
            using(var stream=req.GetRequestStream()) stream.Write(bytes,0,bytes.Length);
        }
        try {
            using(var res=(System.Net.HttpWebResponse)req.GetResponse()) {
                code=(int)res.StatusCode;
                using(var reader=new StreamReader(res.GetResponseStream(),Encoding.UTF8)) return reader.ReadToEnd();
            }
        } catch(System.Net.WebException ex) {
            var res=ex.Response as System.Net.HttpWebResponse;
            code=res==null?0:(int)res.StatusCode; return "";
        }
    }
    static void ScreenStateTests() {
        Check(SubScreenData.Excerpt("**记得**\n牛奶")=="记得 牛奶","excerpt flattens markdown to one line");
        var config=MiniAgentConfig.Default();
        config.Vault=Path.Combine(folder,"screen-vault"); config.NotesFolder="便签";
        string notesDir=Path.Combine(config.Vault,"便签"); Directory.CreateDirectory(notesDir);
        var today=DateTimeOffset.Now;
        var yesterday=today.AddDays(-1);
        File.WriteAllText(Path.Combine(notesDir,"today.md"),StickyNoteStore.Markdown(today,"买菜","记得牛奶",new List<string>{"生活"},null),new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(notesDir,"yesterday.md"),StickyNoteStore.Markdown(yesterday,"昨天的事","已过期",null,null),new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(Path.Combine(notesDir,"yesterday.md"),DateTime.UtcNow.AddMinutes(-5));
        var briefs=new DailyBriefStore(Path.Combine(folder,"screen-briefs"));
        Directory.CreateDirectory(briefs.Directory);
        File.WriteAllText(Path.Combine(briefs.Directory,DateTime.Now.ToString("yyyy-MM-dd")+".today.json"),SampleBrief(DateTime.Now.ToString("yyyy-MM-dd"),"副屏标题","桌面便签","遗留","还没做"),new UTF8Encoding(false));
        var linear=new LinearSnapshot{SourceLabel="test"};
        linear.Projects.Add(new LinearProjectItem{Id="p",Name="桌面便签"});
        linear.Issues.Add(new LinearIssueItem{Identifier="AOX-23",Title="便签转为副屏",StateType="started",StateName="进行中",ProjectId="p",ProjectName="桌面便签",UpdatedAt=DateTimeOffset.Now.ToString("o")});
        linear.Issues.Add(new LinearIssueItem{Identifier="AOX-30",Title="复制按钮",StateType="unstarted",StateName="待办",ProjectId="p",ProjectName="桌面便签",UpdatedAt=DateTimeOffset.Now.ToString("o")});
        var orca=new OrcaSnapshot();
        orca.Agents.Add(new OrcaAgentItem{State="working",AgentType="claude",WorktreeName="desktop-notes",LastAssistantMessage="页面已写好"});
        var state=SubScreenData.Build(config,briefs,()=>linear,()=>orca,DateTime.Now);
        Check(state.notes.Count==1,"subscreen state keeps only today's notes");
        string json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(state);
        Check(json.Contains("买菜") && json.Contains("AOX-23") && !json.Contains("AOX-30") && json.Contains("副屏标题") && json.Contains("desktop-notes"),"subscreen state keeps in-progress issues and drops todo");
        int port; string error;
        string inbox=Path.Combine(folder,"screen-inbox");
        var server=new SubScreenServer(0,()=>state,inbox);
        Check(server.Start(out port,out error) && port>0,"subscreen server binds a local port");
        int code;
        string page=Http("GET","http://127.0.0.1:"+server.Port+"/",null,out code);
        Check(code==200 && page.Contains("副屏") && page.Contains("<canvas") && page.Contains("touch-action"),"subscreen page is the eink board with an ink layer");
        Http("POST","http://127.0.0.1:"+server.Port+"/api/ink","{\"context\":{\"view\":\"todo\"}}",out code);
        Check(code==200 && Directory.GetFiles(inbox,"*-ink.json").Length==1,"ink submission lands in the inbox");
        server.Dispose();
    }
    static void ScreenAgentTests() {
        var config=MiniAgentConfig.Default();
        config.Vault=Path.Combine(folder,"screen-agent-vault"); config.NotesFolder="便签";
        string inbox=Path.Combine(folder,"screen-agent-inbox"); Directory.CreateDirectory(inbox);
        string png="iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        File.WriteAllText(Path.Combine(inbox,"20261203-180000-ink.json"),
            "{\"context\":{\"view\":\"todo\",\"items\":[{\"text\":\"AOX-23\"}]},\"png\":\"data:image/png;base64,"+png+"\"}",new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(inbox,"20261203-180001-voice.json"),"{\"source\":\"ipad\",\"b64\":\"aGk=\"}",new UTF8Encoding(false));
        string previous=null;
        AgyCli.TestCommand=(args,dir)=> {
            previous=args;
            return "{\"status\":\"SUCCESS\",\"structured_output\":{\"summary\":\"记下了牛奶\",\"note\":\"买牛奶\"}}";
        };
        try {
            int ran=SubScreenAgent.Sweep(inbox,config,new AgyCli(),false);
            Check(ran==1,"one ink submission with its voice runs once");
            Check(previous!=null && previous.Contains("AOX-23") && previous.Contains("--json-schema"),"agent prompt carries the page context and a schema");
            string noteDir=Path.Combine(config.Vault,"便签");
            string[] notes=Directory.GetFiles(noteDir,"*.md");
            Check(notes.Length==1 && File.ReadAllText(notes[0],Encoding.UTF8).Contains("买牛奶"),"agent writes the note into today's sticky folder");
            Check(File.Exists(Path.Combine(inbox,"20261203-180000-ink.json.done")) && File.Exists(Path.Combine(inbox,"20261203-180001-voice.json.done")),"ink and voice are marked done");
            Check(SubScreenAgent.Sweep(inbox,config,new AgyCli(),false)==0,"a finished submission is not run again");
            Check(SubScreenAgent.Notice=="记下了牛奶" && SubScreenAgent.Revision>0,"the screen notice updates after the agent runs");
        } finally { AgyCli.TestCommand=null; }
    }
    static void ExitCommandTests() {
        var store=new NotesStore(Path.Combine(folder,"exit","notes.json")); store.Load();
        var w=new NotesWindow(store) { ShowActivated=false,Left=-10000,Top=-10000 }; w.Show(); ShowWindow(new WindowInteropHelper(w).Handle,4); Pump();
        w.Close(); Pump();
        w.WindowState=WindowState.Normal; Pump();
        PostMessage(new WindowInteropHelper(w).Handle,0x0112,new IntPtr(0x1120),IntPtr.Zero); Pump(400);
        Check(!w.IsVisible && !w.IsLoaded,"exit command from the taskbar menu closes the app");
    }
    [STAThread] public static int Main(string[] args) {
        folder=Path.GetFullPath(args[0]); Directory.CreateDirectory(folder); var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        try { LinearBoardTests(); UpdaterTests(); StartupTests(); OrcaDataTests(); MiniAgentDataTests(); StickyDataTests(); StoreTests(); SectionTests(); BriefTests(); RunnerTests(); ScreenStateTests(); ScreenAgentTests(); if(args.Length<2 || args[1]!="--store-only") { UiTests(); MiniAgentUiTests(); StickyUiTests(); EdgeHoverTests(); CloseToTaskbarTests(); ExitCommandTests(); } File.WriteAllLines(Path.Combine(folder,"results.txt"),checks,new UTF8Encoding(false)); app.Shutdown(); return 0; }
        catch(Exception e) { checks.Add("FAIL "+e); File.WriteAllLines(Path.Combine(folder,"results.txt"),checks,new UTF8Encoding(false)); app.Shutdown(); return 1; }
    }
}
