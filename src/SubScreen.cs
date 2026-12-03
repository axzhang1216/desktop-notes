using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace DesktopNotes {
    // 副屏（AOX-23）：局域网 HTTP 服务，给 iPad 浏览器 / PWA 提供今日便签、Linear、总结、智能体，并接收手写与语音。
    // ponytail: 自带 TcpListener 而不是 HttpListener——后者非管理员需要 netsh urlacl；这里只要局域网只读 + 回传，够用。
    public sealed class SubScreenConfig {
        public int Port { get; set; }
        public bool Enabled { get; set; }
        public static string FilePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZoeyDesktopNotes","subscreen.json"); } }
        public static SubScreenConfig Load() {
            try {
                if(File.Exists(FilePath)) {
                    var loaded=new JavaScriptSerializer().Deserialize<SubScreenConfig>(File.ReadAllText(FilePath,Encoding.UTF8));
                    if(loaded!=null && loaded.Port>0) return loaded;
                }
            } catch(Exception) { }
            return new SubScreenConfig { Port=8788,Enabled=true };
        }
    }

    // 发给页面的结构化状态。字段名与 screen/index.html 一一对应。
    public sealed class SubScreenState {
        public string date { get; set; }
        public List<object> notes { get; set; }
        public object brief { get; set; }
        public List<object> groups { get; set; }
        public List<object> agents { get; set; }
        public int pomoSeconds { get; set; }
        public string notice { get; set; }
        public int revision { get; set; }
        public SubScreenState() { notes=new List<object>(); groups=new List<object>(); agents=new List<object>(); pomoSeconds=25*60; notice=""; }
    }

    public static class SubScreenData {
        // 只取今天写下的便签。StickyNoteStore.Recent 已经按修改时间倒序。
        public static List<StickyNoteItem> TodayNotes(MiniAgentConfig config,DateTime now) {
            return StickyNoteStore.Recent(config,40).Where(item=>item.Created.Date==now.Date).ToList();
        }

        // 把便签正文压成一行摘要：去掉标签、图片引用和多余空白，保留前 60 字。
        // 副屏只看正在做的：Linear 的 started，或没给类型时名称是「进行中」。
        public static bool InProgress(LinearIssueItem issue) {
            if(issue==null) return false;
            string type=(issue.StateType??"").Trim().ToLowerInvariant();
            if(type=="started") return true;
            if(type.Length>0) return false;
            string name=(issue.StateName??"").Trim();
            return name=="进行中" || name.Equals("In Progress",StringComparison.OrdinalIgnoreCase);
        }

        public static string Excerpt(string body) {
            string text=StickyNoteStore.PlainText(body??"");
            text=(text??"").Replace("\r"," ").Replace("\n"," ").Trim();
            return text.Length>60?text.Substring(0,60)+"…":text;
        }

        public static SubScreenState Build(MiniAgentConfig config,DailyBriefStore briefs,Func<LinearSnapshot> linear,Func<OrcaSnapshot> orca,DateTime now) {
            var state=new SubScreenState { date=now.ToString("o",CultureInfo.InvariantCulture) };
            try {
                foreach(StickyNoteItem item in TodayNotes(config,now)) {
                    state.notes.Add(new Dictionary<string,object> {
                        {"title",item.Title},{"created",item.Created.ToString("o",CultureInfo.InvariantCulture)},
                        {"tags",item.Tags},{"excerpt",Excerpt(item.Body)}
                    });
                }
            } catch(Exception) { }
            try { briefs.Load(); } catch(Exception) { }
            DailyBrief brief=briefs.Today;
            if(brief!=null) state.brief=new Dictionary<string,object> {
                {"headline",brief.Headline},
                {"generated",brief.Generated==null?null:brief.Generated.Value.ToString("o",CultureInfo.InvariantCulture)},
                {"projects",brief.Projects.Select(p=>new Dictionary<string,object>{{"project",p.Project},{"done",p.Done},{"pending",p.Pending}}).ToList()}
            };
            try {
                foreach(LinearIssueGroup group in LinearIssueGroups.Build(linear())) {
                    var issues=group.Issues.Where(InProgress).Select(i=>new Dictionary<string,object>{
                        {"identifier",i.Identifier},{"title",i.Title},{"url",i.Url},{"state",i.StateName},{"type",i.StateType}
                    }).ToList();
                    if(issues.Count==0) continue;
                    state.groups.Add(new Dictionary<string,object> { {"title",group.Title}, {"issues",issues} });
                }
            } catch(Exception) { }
            try {
                foreach(OrcaAgentItem agent in orca().Visible(null)) {
                    state.agents.Add(new Dictionary<string,object> {
                        {"title",agent.Title},{"agent",agent.AgentName},{"state",OrcaSnapshot.StateLabel(agent.State)},
                        {"message",agent.LastAssistantMessage??""}
                    });
                }
            } catch(Exception) { }
            state.notice=SubScreenAgent.Notice;
            state.revision=SubScreenAgent.Revision;
            return state;
        }
    }

    // 副屏回传 → agy 决定写什么 → 存进今日便签。页面靠 revision 自己刷新。
    public static class SubScreenAgent {
        static readonly object gate=new object();
        static string notice="";
        static int revision;
        public static string Notice { get { lock(gate) return notice; } }
        public static int Revision { get { lock(gate) return revision; } }

        public static void Publish(string text) {
            lock(gate) { notice=text??""; revision++; }
        }

        public static byte[] DecodeDataUrl(string value) {
            if(string.IsNullOrWhiteSpace(value)) return null;
            int comma=value.IndexOf(',');
            string payload=comma>=0?value.Substring(comma+1):value;
            try { return Convert.FromBase64String(payload); } catch(Exception) { return null; }
        }

        public static int Sweep(string inbox,MiniAgentConfig config,AgyCli agy,bool waitForVoice) {
            if(string.IsNullOrWhiteSpace(inbox) || !Directory.Exists(inbox) || config==null) return 0;
            int done=0;
            var pending=Directory.GetFiles(inbox).Where(IsPending).OrderBy(Path.GetFileName).ToList();
            var voices=pending.Where(IsVoice).ToList();
            foreach(string ink in pending.Where(IsInk)) {
                if(waitForVoice && File.GetLastWriteTimeUtc(ink)>DateTime.UtcNow.AddSeconds(-2)) continue;
                string voice=voices.FirstOrDefault(path=>!HasDone(path));
                if(Consume(ink,voice,config,agy??new AgyCli())) { done++; if(voice!=null) voices.Remove(voice); }
            }
            foreach(string voice in voices.Where(path=>!HasDone(path))) {
                if(waitForVoice && File.GetLastWriteTimeUtc(voice)>DateTime.UtcNow.AddSeconds(-2)) continue;
                if(Consume(null,voice,config,agy??new AgyCli())) done++;
            }
            return done;
        }

        static bool IsInk(string path) { return path.EndsWith("-ink.json",StringComparison.OrdinalIgnoreCase); }
        static bool IsVoice(string path) {
            return path.EndsWith("-voice.json",StringComparison.OrdinalIgnoreCase) || path.EndsWith("-voice-pc.wav",StringComparison.OrdinalIgnoreCase);
        }
        static bool HasDone(string path) { return File.Exists(path+".done"); }
        static bool IsPending(string path) { return (IsInk(path) || IsVoice(path)) && !HasDone(path); }

        static bool Consume(string ink,string voice,MiniAgentConfig config,AgyCli agy) {
            string key=ink??voice;
            try {
                byte[] png;
                string prompt=BuildPrompt(ink,voice,out png);
                Dictionary<string,object> command=Ask(agy,config,prompt);
                string note=Field(command,"note"), summary=Field(command,"summary");
                string saved=null;
                if(!string.IsNullOrWhiteSpace(note)) {
                    var images=new List<StickyAttachment>();
                    if(png!=null && png.Length>0) images.Add(new StickyAttachment { Extension="png", Bytes=png });
                    StickyNoteStore.Save(config,note.Trim(),images.Count==0?null:images,out saved);
                }
                if(string.IsNullOrWhiteSpace(summary)) summary=string.IsNullOrWhiteSpace(saved)?"没有要执行的操作":"已写入便签";
                Publish(summary);
                NotesStore.WriteAtomic(key+".result.json",new JavaScriptSerializer().Serialize(new Dictionary<string,object>{{"summary",summary},{"saved",saved??""}}),false);
            } catch(Exception e) {
                Publish("处理失败："+e.Message);
            }
            try { File.WriteAllText(key+".done",DateTime.Now.ToString("o",CultureInfo.InvariantCulture),Encoding.UTF8); if(voice!=null && voice!=key) File.WriteAllText(voice+".done","claimed",Encoding.UTF8); }
            catch(Exception) { return false; }
            return true;
        }

        static string Field(Dictionary<string,object> command,string key) {
            object value;
            return command!=null && command.TryGetValue(key,out value)?value as string:null;
        }

        static Dictionary<string,object> Ask(AgyCli agy,MiniAgentConfig config,string prompt) {
            if(agy==null || !agy.Found) throw new InvalidOperationException("没有找到 agy，回传已留下但没有执行。");
            string schema=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZoeyDesktopNotes","subscreen","command.schema.json");
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(schema));
                if(!File.Exists(schema)) File.WriteAllText(schema,"{\"type\":\"object\",\"properties\":{\"summary\":{\"type\":\"string\"},\"note\":{\"type\":\"string\"}},\"required\":[\"summary\",\"note\"]}",Encoding.UTF8);
            } catch(Exception) { schema=null; }
            AgyRunResult run=agy.Run(AgyCli.DefaultModel,prompt,config.Vault,120,schema);
            if(!string.IsNullOrWhiteSpace(run.Error) && run.StructuredOutput==null) throw new InvalidOperationException(run.Error);
            return AgyCli.ExtractJsonObject(run);
        }

        public static string BuildPrompt(string ink,string voice,out byte[] png) {
            png=null;
            var serializer=new JavaScriptSerializer { MaxJsonLength=16*1024*1024 };
            string context="{}";
            if(!string.IsNullOrWhiteSpace(ink) && File.Exists(ink)) {
                var fields=serializer.DeserializeObject(File.ReadAllText(ink,Encoding.UTF8)) as Dictionary<string,object>;
                if(fields!=null) {
                    object rawPng;
                    if(fields.TryGetValue("png",out rawPng)) png=DecodeDataUrl(rawPng as string);
                    fields.Remove("png");
                    fields.Remove("strokes");
                    context=serializer.Serialize(fields);
                }
            }
            string voicePath=MaterializeVoice(voice);
            if(png!=null && !string.IsNullOrWhiteSpace(ink)) {
                try { File.WriteAllBytes(Path.ChangeExtension(ink,".png"),png); } catch(Exception) { }
            }
            return "你是桌面便签副屏的执行器。用户对着当前页面圈画，并可能附了一段语音。\n"
                +"上下文："+context+"\n"
                +"笔迹图片："+(png==null?"无":Path.ChangeExtension(ink,".png"))+"\n"
                +"语音文件："+(voicePath??"无")+"\n"
                +"如果用户是在记一件事，把要保存的正文放进 note；没有明确要记的内容就让 note 为空字符串。summary 用一句中文说明结果。不要删除任何文件。";
        }

        static string MaterializeVoice(string voice) {
            if(string.IsNullOrWhiteSpace(voice) || !File.Exists(voice)) return null;
            if(voice.EndsWith(".wav",StringComparison.OrdinalIgnoreCase)) return voice;
            try {
                var fields=new JavaScriptSerializer { MaxJsonLength=16*1024*1024 }.DeserializeObject(File.ReadAllText(voice,Encoding.UTF8)) as Dictionary<string,object>;
                object raw;
                if(fields==null || !fields.TryGetValue("b64",out raw)) return voice;
                byte[] bytes=DecodeDataUrl(raw as string);
                if(bytes==null || bytes.Length==0) return voice;
                string path=Path.ChangeExtension(voice,".webm");
                File.WriteAllBytes(path,bytes);
                return path;
            } catch(Exception) { return voice; }
        }
    }

    // PC 端麦克风录音：网页点「语音」时由电脑录，比 iPad 本地录音少一步 HTTPS。
    // ponytail: 直接上 winmm waveIn，单缓冲；要长时间录再改分块写盘。
    public sealed class PcVoiceRecorder : IDisposable {
        const int WAVE_MAPPER=-1, CALLBACK_FUNCTION=0x00030000, SAMPLE_RATE=16000, MAX_BYTES=SAMPLE_RATE*2*60*30;
        [StructLayout(LayoutKind.Sequential)] struct WaveFormatEx { public short wFormatTag,wChannels; public int nSamplesPerSec,nAvgBytesPerSec; public short nBlockAlign,wBitsPerSample; public short cbSize; }
        [StructLayout(LayoutKind.Sequential)] struct WaveHdr { public IntPtr lpData; public int dwBufferLength,dwBytesRecorded; public IntPtr dwUser; public int dwFlags,dwLoops; public IntPtr lpNext,reserved; }
        delegate void WaveCallback(IntPtr handle,int message,IntPtr instance,IntPtr param1,IntPtr param2);
        [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr handle,int device,ref WaveFormatEx format,WaveCallback callback,IntPtr instance,int flags);
        [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr handle,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr handle,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr handle,IntPtr header,int size);
        [DllImport("winmm.dll")] static extern int waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInStop(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] static extern int waveInClose(IntPtr handle);

        readonly object gate=new object();
        IntPtr handle, data, headerPtr;
        WaveCallback callback;
        volatile bool active;

        public bool Active { get { return active; } }

        public bool Start() {
            lock(gate) {
                if(active) return true;
                var format=new WaveFormatEx { wFormatTag=1,wChannels=1,nSamplesPerSec=SAMPLE_RATE,nAvgBytesPerSec=SAMPLE_RATE*2,nBlockAlign=2,wBitsPerSample=16 };
                callback=OnWave;
                if(waveInOpen(out handle,WAVE_MAPPER,ref format,callback,IntPtr.Zero,CALLBACK_FUNCTION)!=0) return false;
                data=Marshal.AllocHGlobal(MAX_BYTES);
                var hdr=new WaveHdr { lpData=data,dwBufferLength=MAX_BYTES };
                headerPtr=Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WaveHdr)));
                Marshal.StructureToPtr(hdr,headerPtr,false);
                if(waveInPrepareHeader(handle,headerPtr,Marshal.SizeOf(typeof(WaveHdr)))!=0 || waveInAddBuffer(handle,headerPtr,Marshal.SizeOf(typeof(WaveHdr)))!=0 || waveInStart(handle)!=0) {
                    Release(); return false;
                }
                active=true; return true;
            }
        }

        void OnWave(IntPtr h,int message,IntPtr instance,IntPtr p1,IntPtr p2) { }

        // 返回写入的 wav 路径；没在录时返回 null。
        public string Stop(string folder) {
            lock(gate) {
                if(!active) return null;
                active=false;
                waveInStop(handle); waveInReset(handle);
                waveInUnprepareHeader(handle,headerPtr,Marshal.SizeOf(typeof(WaveHdr)));
                var hdr=(WaveHdr)Marshal.PtrToStructure(headerPtr,typeof(WaveHdr));
                int bytes=Math.Max(0,Math.Min(hdr.dwBytesRecorded,hdr.dwBufferLength));
                byte[] pcm=new byte[bytes];
                if(bytes>0) Marshal.Copy(data,pcm,0,bytes);
                Release();
                if(bytes<=0) return null;
                Directory.CreateDirectory(folder);
                string path=Path.Combine(folder,DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-voice-pc.wav");
                WriteWav(path,pcm);
                return path;
            }
        }

        static void WriteWav(string path,byte[] pcm) {
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) {
                using(var writer=new BinaryWriter(file)) {
                    int rate=SAMPLE_RATE;
                    writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36+pcm.Length);
                    writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                    writer.Write((short)1); writer.Write((short)1); writer.Write(rate); writer.Write(rate*2);
                    writer.Write((short)2); writer.Write((short)16);
                    writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(pcm.Length);
                    writer.Write(pcm);
                }
            }
        }

        void Release() {
            try { if(headerPtr!=IntPtr.Zero) { waveInUnprepareHeader(handle,headerPtr,Marshal.SizeOf(typeof(WaveHdr))); Marshal.FreeHGlobal(headerPtr); } } catch(Exception) { }
            try { if(data!=IntPtr.Zero) Marshal.FreeHGlobal(data); } catch(Exception) { }
            try { if(handle!=IntPtr.Zero) waveInClose(handle); } catch(Exception) { }
            headerPtr=IntPtr.Zero; data=IntPtr.Zero; handle=IntPtr.Zero;
        }

        public void Dispose() { Stop(Path.GetTempPath()); }
    }

    public sealed class SubScreenServer : IDisposable {
        const string AssetPrefix="SubScreen.";
        readonly int port;
        readonly Func<SubScreenState> state;
        readonly string inbox;
        readonly PcVoiceRecorder recorder=new PcVoiceRecorder();
        readonly MiniAgentConfig agentConfig;
        TcpListener listener;
        Thread thread;
        Thread agentThread;
        volatile bool running;

        public SubScreenServer(int port,Func<SubScreenState> state,string inbox,MiniAgentConfig agentConfig=null) {
            this.port=port; this.state=state; this.inbox=inbox; this.agentConfig=agentConfig;
        }

        public bool Start(out int actualPort,out string error) {
            error=null; actualPort=port;
            for(int attempt=0;attempt<8;attempt++) {
                int candidate=port+attempt;
                try {
                    var listenerAttempt=new TcpListener(IPAddress.Any,candidate);
                    listenerAttempt.Start();
                    listener=listenerAttempt; actualPort=((IPEndPoint)listenerAttempt.LocalEndpoint).Port;
                    Directory.CreateDirectory(inbox);
                    running=true;
                    thread=new Thread(Loop) { IsBackground=true,Name="SubScreen" };
                    thread.Start();
                    if(agentConfig!=null) {
                        var agy=new AgyCli();
                        agentThread=new Thread(()=> {
                            while(running) {
                                try { SubScreenAgent.Sweep(inbox,agentConfig,agy,true); } catch(Exception) { }
                                Thread.Sleep(2000);
                            }
                        }) { IsBackground=true,Name="SubScreenAgent" };
                        agentThread.Start();
                    }
                    return true;
                } catch(SocketException e) { error=e.Message; }
            }
            return false;
        }

        void Loop() {
            while(running) {
                TcpClient client;
                try { client=listener.AcceptTcpClient(); } catch(Exception) { break; }
                TcpClient captured=client;
                ThreadPool.QueueUserWorkItem(_ => { try { Handle(captured); } catch(Exception) { } finally { try { captured.Close(); } catch(Exception) { } } });
            }
        }

        void Handle(TcpClient client) {
            client.ReceiveTimeout=8000;
            using(var stream=client.GetStream()) {
                var head=new MemoryStream();
                byte[] one=new byte[1];
                while(head.Length<16*1024) {
                    int n=stream.Read(one,0,1);
                    if(n<=0) return;
                    head.WriteByte(one[0]);
                    byte[] h=head.GetBuffer(); int len=(int)head.Length;
                    if(len>=4 && h[len-4]=='\r' && h[len-3]=='\n' && h[len-2]=='\r' && h[len-1]=='\n') break;
                }
                string header=Encoding.ASCII.GetString(head.GetBuffer(),0,(int)head.Length);
                string[] lines=header.Split(new[]{"\r\n"},StringSplitOptions.None);
                string[] request=lines.Length>0?lines[0].Split(' '):new string[0];
                if(request.Length<2) return;
                string method=request[0], path=request[1].Split('?')[0];
                int length=0;
                for(int i=1;i<lines.Length;i++) {
                    if(lines[i].StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)) int.TryParse(lines[i].Substring(15).Trim(),out length);
                }
                byte[] body=new byte[0];
                if(length>0) {
                    if(length>8*1024*1024) { Write(stream,413,"text/plain; charset=utf-8",Encoding.UTF8.GetBytes("too large")); return; }
                    body=new byte[length]; int read=0;
                    while(read<length) { int n=stream.Read(body,read,length-read); if(n<=0) break; read+=n; }
                }
                Route(method,path,body,stream);
            }
        }

        void Route(string method,string path,byte[] body,Stream stream) {
            if(path=="/" || path=="/index.html") { Write(stream,200,"text/html; charset=utf-8",Asset("index.html")); return; }
            if(path=="/manifest.webmanifest") { Write(stream,200,"application/manifest+json; charset=utf-8",Asset("manifest.webmanifest")); return; }
            if(path=="/icon.png") { Write(stream,200,"image/png",Asset("icon.png")); return; }
            if(path=="/api/state") { Write(stream,200,"application/json; charset=utf-8",Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength=8*1024*1024 }.Serialize(state()))); return; }
            if(path=="/api/ink" && method=="POST") { Save("ink",body); Json(stream,"{\"ok\":true}"); return; }
            if(path=="/api/voice" && method=="POST") { Save("voice",body); Json(stream,"{\"ok\":true}"); return; }
            if(path=="/api/voice/start" && method=="POST") { Json(stream,recorder.Start()?"{\"ok\":true}":"{\"ok\":false,\"error\":\"麦克风不可用\"}"); return; }
            if(path=="/api/voice/stop" && method=="POST") {
                string saved=recorder.Stop(inbox);
                Json(stream,saved==null?"{\"ok\":false}":"{\"ok\":true}");
                return;
            }
            Write(stream,404,"text/plain; charset=utf-8",Encoding.UTF8.GetBytes("not found"));
        }

        static void Json(Stream stream,string json) { Write(stream,200,"application/json; charset=utf-8",Encoding.UTF8.GetBytes(json)); }

        // 每条提交写成一个带时间戳的文件，PC 端 Agent 直接读这个文件夹即可。
        void Save(string kind,byte[] body) {
            string name=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+"-"+kind+".json";
            NotesStore.WriteAtomic(Path.Combine(inbox,name),Encoding.UTF8.GetString(body),false);
        }

        static void Write(Stream stream,int code,string type,byte[] payload) {
            string reason=code==200?"OK":code==404?"Not Found":code==413?"Payload Too Large":"Error";
            byte[] head=Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" "+reason+"\r\nContent-Type: "+type+"\r\nContent-Length: "+payload.Length+"\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
            stream.Write(head,0,head.Length); stream.Write(payload,0,payload.Length); stream.Flush();
        }

        // 页面随 exe 一起编译（build.ps1 的 /resource:），不依赖源码目录。
        static byte[] Asset(string name) {
            try {
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream(AssetPrefix+name)) {
                    if(stream==null) return new byte[0];
                    using(var memory=new MemoryStream()) { stream.CopyTo(memory); return memory.ToArray(); }
                }
            } catch(Exception) { return new byte[0]; }
        }

        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public void Dispose() {
            running=false;
            try { if(listener!=null) listener.Stop(); } catch(Exception) { }
            try { recorder.Dispose(); } catch(Exception) { }
        }
    }

    // 程序入口挂一行即可启动；端口被占用时自动顺延并写到 subscreen.json 里，方便下次固定。
    public static class SubScreenIntegration {
        public static SubScreenServer Current { get; private set; }
        public static string Address { get; private set; }

        public static void Start(MiniAgentConfig config) {
            var settings=SubScreenConfig.Load();
            if(!settings.Enabled) return;
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string inbox=Path.Combine(local,"ZoeyDesktopNotes","subscreen","inbox");
            var briefs=new DailyBriefStore();
            // ponytail: Linear / Orca 各缓存 30 秒，页面 15 秒轮询不会把命令行打满。
            LinearSnapshot linearCache=null; DateTime linearAt=DateTime.MinValue;
            OrcaSnapshot orcaCache=null; DateTime orcaAt=DateTime.MinValue;
            Func<LinearSnapshot> linear=()=>{
                if(linearCache!=null && (DateTime.Now-linearAt).TotalSeconds<30) return linearCache;
                linearCache=OrcaLinearClient.Load(); linearAt=DateTime.Now; return linearCache;
            };
            Func<OrcaSnapshot> orca=()=>{
                if(orcaCache!=null && (DateTime.Now-orcaAt).TotalSeconds<30) return orcaCache;
                orcaCache=new OrcaCli().Load(true); orcaAt=DateTime.Now; return orcaCache;
            };
            var server=new SubScreenServer(settings.Port,
                ()=>SubScreenData.Build(config,briefs,linear,orca,DateTime.Now),
                inbox,config);
            int actual; string error;
            if(!server.Start(out actual,out error)) return;
            Current=server;
            Address="http://"+LocalAddress()+":"+actual+"/";
            try { File.WriteAllText(Path.Combine(local,"ZoeyDesktopNotes","subscreen","url.txt"),Address,Encoding.UTF8); } catch(Exception) { }
            if(actual!=settings.Port) {
                try { settings.Port=actual; NotesStore.WriteAtomic(SubScreenConfig.FilePath,new JavaScriptSerializer().Serialize(settings),false); } catch(Exception) { }
            }
        }

        // 取局域网 IPv4：优先 192.168 / 10. / 172.16-31，不然退回第一个非回环地址。
        static string LocalAddress() {
            try {
                var candidates=System.Net.Dns.GetHostAddresses(System.Net.Dns.GetHostName())
                    .Where(a=>a.AddressFamily==AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                    .OrderByDescending(a=>a.ToString().StartsWith("192.168.") || a.ToString().StartsWith("10.") || a.ToString().StartsWith("172."))
                    .ToList();
                if(candidates.Count>0) return candidates[0].ToString();
            } catch(Exception) { }
            return "127.0.0.1";
        }
    }
}
