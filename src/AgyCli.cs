using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopNotes {
    public sealed class AgyRunResult {
        public string Text { get; set; }
        public string Error { get; set; }
        public string ConversationId { get; set; }
        public Dictionary<string,object> StructuredOutput { get; set; }
        public int ToolCalls { get; set; }
    }

    public sealed class AgyCli {
        public const string DefaultModel="gemini-4-hydrogen-medium";
        // 测试替身：(arguments, workingDirectory) => stdout 文本；为 null 时调用本机 agy.exe。
        public static Func<string,string,string> TestCommand;
        readonly string executable;

        public AgyCli(string executable=null) { this.executable=string.IsNullOrWhiteSpace(executable)?Detect():executable.Trim(); }
        public bool Found { get { return TestCommand!=null || !string.IsNullOrWhiteSpace(executable); } }
        public string Executable { get { return executable; } }

        public static string Detect() {
            var candidates=new List<string>();
            string local=Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if(!string.IsNullOrWhiteSpace(local)) candidates.Add(Path.Combine(local,"agy","bin","agy.exe"));
            string profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if(!string.IsNullOrWhiteSpace(profile)) candidates.Add(Path.Combine(profile,".agy","bin","agy.exe"));
            foreach(string candidate in candidates) if(File.Exists(candidate)) return candidate;
            string path=Environment.GetEnvironmentVariable("PATH");
            if(!string.IsNullOrWhiteSpace(path)) {
                foreach(string folder in path.Split(';')) {
                    string trimmed=(folder??"").Trim().Trim('"');
                    if(trimmed.Length==0) continue;
                    string exe=Path.Combine(trimmed,"agy.exe");
                    if(File.Exists(exe)) return exe;
                }
            }
            return null;
        }

        public static string Quote(string value) {
            if(string.IsNullOrEmpty(value)) return "\"\"";
            if(value.IndexOfAny(new[] { ' ','\t','\n','\r','\v','"' })<0) return value;
            var result=new StringBuilder("\"");
            int slashes=0;
            foreach(char c in value) {
                if(c=='\\') { slashes++; continue; }
                if(c=='"') { result.Append('\\',slashes*2+1); result.Append('"'); slashes=0; }
                else { result.Append('\\',slashes); result.Append(c); slashes=0; }
            }
            result.Append('\\',slashes*2);
            result.Append('"');
            return result.ToString();
        }

        public static string BuildArguments(string model,string prompt,string outputFormat,int timeoutSeconds,string jsonSchemaPath=null,string conversationId=null,bool skipPermissions=false) {
            string chosenModel=string.IsNullOrWhiteSpace(model)?DefaultModel:model.Trim();
            string format=string.IsNullOrWhiteSpace(outputFormat)?"json":outputFormat.Trim();
            int seconds=Math.Max(15,timeoutSeconds);
            var args=new List<string> {
                "--model",chosenModel,
                "--disable-slash-commands",
                "--output-format",format,
                "--print-timeout",seconds.ToString(CultureInfo.InvariantCulture)+"s"
            };
            if(skipPermissions) args.Add("--dangerously-skip-permissions");
            if(!string.IsNullOrWhiteSpace(jsonSchemaPath)) { args.Add("--json-schema"); args.Add(jsonSchemaPath); }
            if(!string.IsNullOrWhiteSpace(conversationId)) { args.Add("--conversation"); args.Add(conversationId.Trim()); }
            args.Add("--print="+(prompt??""));
            return string.Join(" ",args.Select(Quote).ToArray());
        }

        public AgyRunResult Run(string model,string prompt,string workingDirectory,int timeoutSeconds=180,string jsonSchemaPath=null,string conversationId=null,bool skipPermissions=false,bool stream=false,Action<string> progress=null,Func<bool> cancelled=null) {
            var result=new AgyRunResult();
            string format=stream?"stream-json":"json";
            string arguments=BuildArguments(model,prompt,format,timeoutSeconds,jsonSchemaPath,conversationId,skipPermissions);

            if(TestCommand!=null) {
                try {
                    string raw=TestCommand(arguments,workingDirectory)??"";
                    ParseOutput(raw,stream,result,progress);
                    if(result.Text==null && result.StructuredOutput==null && result.Error==null) result.Error="agy 没有返回内容。";
                } catch(Exception e) { result.Error=e.Message; }
                return result;
            }

            if(string.IsNullOrWhiteSpace(executable)) {
                result.Error="没有找到 agy 命令行。请确认已安装 Antigravity CLI（agy）。";
                return result;
            }

            string workDir=string.IsNullOrWhiteSpace(workingDirectory)?DefaultWorkDirectory():workingDirectory;
            try { Directory.CreateDirectory(workDir); } catch(Exception e) { result.Error="无法创建 agy 工作目录："+e.Message; return result; }

            var error=new StringBuilder();
            var info=new ProcessStartInfo {
                FileName=executable,
                Arguments=arguments,
                WorkingDirectory=workDir,
                UseShellExecute=false,
                CreateNoWindow=true,
                RedirectStandardOutput=true,
                RedirectStandardError=true,
                StandardOutputEncoding=new UTF8Encoding(false),
                StandardErrorEncoding=new UTF8Encoding(false),
                WindowStyle=ProcessWindowStyle.Hidden
            };

            int seconds=Math.Max(20,timeoutSeconds);
            var watch=Stopwatch.StartNew();
            var allOut=new StringBuilder();
            try {
                using(var process=new Process { StartInfo=info }) {
                    process.OutputDataReceived+=(s,e)=> {
                        if(e.Data==null) return;
                        lock(allOut) allOut.AppendLine(e.Data);
                        if(stream) try { ParseStreamLine(e.Data,result,progress); } catch(Exception) { }
                    };
                    process.ErrorDataReceived+=(s,e)=> { if(e.Data!=null) lock(error) error.AppendLine(e.Data); };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    while(!process.WaitForExit(200)) {
                        if(cancelled!=null && cancelled()) { try { process.Kill(); } catch(Exception) { } result.Error="已取消。"; break; }
                        if(watch.Elapsed.TotalSeconds>seconds+15) { try { process.Kill(); } catch(Exception) { } result.Error="agy 执行超时（"+seconds+" 秒）。"; break; }
                    }
                    try { process.WaitForExit(); } catch(Exception) { }
                    if(!stream) ParseOutput(allOut.ToString(),false,result,progress);
                    if(result.Error==null && process.ExitCode!=0) {
                        string detail=LastLine(error.ToString());
                        if(detail.Length==0) detail=LastLine(allOut.ToString());
                        result.Error=detail.Length==0?"agy 退出码 "+process.ExitCode+"。":detail;
                    }
                }
            } catch(Exception e) {
                result.Error="启动 agy 失败："+e.Message;
            }
            if(result.Text==null && result.StructuredOutput==null && result.Error==null) {
                string detail=LastLine(error.ToString());
                if(detail.Length==0) detail=LastLine(allOut.ToString());
                result.Error=detail.Length==0?"agy 没有返回内容。":detail;
            }
            return result;
        }

        public static string DefaultWorkDirectory() {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZoeyDesktopNotes","agy-work");
        }

        public static void ParseOutput(string output,bool stream,AgyRunResult result,Action<string> progress) {
            string[] lines=(output??"").Replace("\r","").Split('\n');
            if(stream) {
                foreach(string line in lines) ParseStreamLine(line,result,progress);
                return;
            }
            for(int i=lines.Length-1;i>=0;i--) {
                string line=lines[i].Trim().TrimStart('\uFEFF');
                if(!line.StartsWith("{",StringComparison.Ordinal)) continue;
                try {
                    var root=Serializer().DeserializeObject(line) as Dictionary<string,object>;
                    if(root==null) continue;
                    if(ApplyResultObject(root,result)) return;
                } catch(Exception) { }
            }
        }

        public static void ParseStreamLine(string line,AgyRunResult result,Action<string> progress) {
            if(string.IsNullOrWhiteSpace(line)) return;
            string trimmed=line.Trim().TrimStart('\uFEFF');
            if(!trimmed.StartsWith("{",StringComparison.Ordinal)) return;
            var root=Serializer().DeserializeObject(trimmed) as Dictionary<string,object>;
            if(root==null) return;
            string ev=Str(root,"event");
            string cid=Str(root,"conversation_id");
            if(!string.IsNullOrWhiteSpace(cid)) result.ConversationId=cid;

            if(ev=="step_update") {
                var update=Dict(root,"step_update");
                if(update==null) return;
                string stepCid=Str(update,"conversation_id");
                if(!string.IsNullOrWhiteSpace(stepCid)) result.ConversationId=stepCid;
                if(Str(update,"step_type")=="tool" && Str(update,"state")=="ACTIVE") {
                    result.ToolCalls++;
                    string tool=(Str(update,"tool_name")??"").ToLowerInvariant();
                    if(progress!=null) {
                        bool reading=tool=="read_file" || tool=="view_file";
                        progress(reading?"正在阅读笔记…":"正在搜索笔记…");
                    }
                }
                return;
            }
            if(ev=="result") {
                var payload=Dict(root,"result");
                if(payload!=null) ApplyResultObject(payload,result);
                return;
            }
            if(ev=="error") {
                string err=Str(root,"error")??Str(root,"message");
                if(!string.IsNullOrWhiteSpace(err)) result.Error=err;
                return;
            }
            // 兼容直接返回单个 result JSON 对象的输出。
            if(string.IsNullOrEmpty(ev)) ApplyResultObject(root,result);
        }

        static bool ApplyResultObject(Dictionary<string,object> obj,AgyRunResult result) {
            string status=Str(obj,"status");
            string response=Str(obj,"response");
            var structured=Dict(obj,"structured_output");
            string cid=Str(obj,"conversation_id");
            string err=Str(obj,"error")??Str(obj,"error_message");
            if(status==null && response==null && structured==null && err==null) return false;
            if(!string.IsNullOrWhiteSpace(cid)) result.ConversationId=cid;
            if(!string.IsNullOrWhiteSpace(status) && !string.Equals(status,"SUCCESS",StringComparison.OrdinalIgnoreCase)) {
                result.Error=string.IsNullOrWhiteSpace(err)?"agy 返回状态："+status:err;
                return true;
            }
            if(!string.IsNullOrWhiteSpace(err)) { result.Error=err; return true; }
            if(structured!=null) result.StructuredOutput=structured;
            if(response!=null) result.Text=response.Trim();
            result.Error=null;
            return true;
        }

        public static Dictionary<string,object> ExtractJsonObject(AgyRunResult run) {
            if(run==null) return null;
            if(run.StructuredOutput!=null) return run.StructuredOutput;
            return ExtractJsonObjectFromText(run.Text);
        }

        public static Dictionary<string,object> ExtractJsonObjectFromText(string text) {
            if(string.IsNullOrWhiteSpace(text)) return null;
            string cleaned=text.Trim();
            // 优先尝试整体直接反序列化。
            try {
                var direct=Serializer().DeserializeObject(cleaned) as Dictionary<string,object>;
                if(direct!=null) return direct;
            } catch(Exception) { }
            // 提取最后一个完整的 {...} JSON 块（兼容 markdown 代码块或前置思考句）。
            for(int end=cleaned.LastIndexOf('}');end>=0;end=cleaned.LastIndexOf('}',end-1)) {
                int start=FindMatchingBrace(cleaned,end);
                if(start<0) continue;
                string slice=cleaned.Substring(start,end-start+1);
                try {
                    var parsed=Serializer().DeserializeObject(slice) as Dictionary<string,object>;
                    if(parsed!=null) return parsed;
                } catch(Exception) { }
            }
            return null;
        }

        static int FindMatchingBrace(string text,int endIndex) {
            int depth=0;
            bool inString=false;
            for(int i=endIndex;i>=0;i--) {
                char c=text[i];
                if(c=='"') {
                    int slashes=0;
                    for(int j=i-1;j>=0 && text[j]=='\\';j--) slashes++;
                    if(slashes%2==0) inString=!inString;
                    continue;
                }
                if(inString) continue;
                if(c=='}') depth++;
                else if(c=='{') {
                    depth--;
                    if(depth==0) return i;
                }
            }
            return -1;
        }

        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024,RecursionLimit=80 }; }
        static Dictionary<string,object> Dict(Dictionary<string,object> source,string key) {
            object value; return source!=null && source.TryGetValue(key,out value)?value as Dictionary<string,object>:null;
        }
        static string Str(Dictionary<string,object> source,string key) {
            object value; return source!=null && source.TryGetValue(key,out value) && value!=null?Convert.ToString(value,CultureInfo.InvariantCulture):null;
        }
        static string LastLine(string value) {
            string[] lines=(value??"").Replace("\r","").Split('\n');
            for(int i=lines.Length-1;i>=0;i--) {
                string line=lines[i].Trim();
                if(line.Length>0 && !line.StartsWith("Antigravity proxy enabled",StringComparison.OrdinalIgnoreCase)) {
                    return line.Length>160?line.Substring(0,160)+"…":line;
                }
            }
            return "";
        }
    }
}
