using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DesktopNotes {
    public sealed class DailyBriefProject {
        public string Project { get; set; }
        public List<string> Done { get; set; }
        public List<string> Pending { get; set; }
        public string UserAction { get; set; }
        public DailyBriefProject() { Project=""; Done=new List<string>(); Pending=new List<string>(); UserAction=""; }
    }

    public sealed class DailyBrief {
        public string Date { get; set; }
        public string GeneratedAt { get; set; }
        public string Headline { get; set; }
        public string Notes { get; set; }
        public int Episodes { get; set; }
        public int Agents { get; set; }
        public int LinearIssues { get; set; }
        public string Source { get; set; }
        public string Model { get; set; }
        public List<DailyBriefProject> Projects { get; set; }
        public DailyBrief() { Date=""; GeneratedAt=""; Headline=""; Notes=""; Source=""; Model=""; Projects=new List<DailyBriefProject>(); }
        public DateTimeOffset? Generated {
            get {
                DateTimeOffset value;
                if(string.IsNullOrWhiteSpace(GeneratedAt)) return null;
                return DateTimeOffset.TryParse(GeneratedAt,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out value)?(DateTimeOffset?)value:null;
            }
        }
    }

    public sealed class DailyBriefDay {
        public string Label { get; private set; }
        public DailyBrief Brief { get; private set; }
        public DailyBriefDay(string label,DailyBrief brief) { Label=label; Brief=brief; }
    }

    public sealed class DailyBriefConfig {
        public string Model { get; set; }
        public string AgyPath { get; set; }
        public string OrcaPath { get; set; }
        public int TimeoutSeconds { get; set; }

        public static string DefaultPath() {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZoeyDesktopNotes","brief.json");
        }
        public static DailyBriefConfig Default() {
            return new DailyBriefConfig { Model=AgyCli.DefaultModel,TimeoutSeconds=180 };
        }
        public static DailyBriefConfig Load(string path=null) {
            string file=string.IsNullOrWhiteSpace(path)?DefaultPath():path;
            var fallback=Default();
            try {
                if(File.Exists(file)) {
                    var loaded=new JavaScriptSerializer { MaxJsonLength=1024*1024 }.Deserialize<DailyBriefConfig>(File.ReadAllText(file,Encoding.UTF8));
                    if(loaded!=null) {
                        if(string.IsNullOrWhiteSpace(loaded.Model)) loaded.Model=fallback.Model;
                        if(loaded.TimeoutSeconds<20) loaded.TimeoutSeconds=fallback.TimeoutSeconds;
                        return loaded;
                    }
                }
            } catch(Exception) { }
            try {
                if(!File.Exists(file)) {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    NotesStore.WriteAtomic(file,new JavaScriptSerializer().Serialize(fallback),false);
                }
            } catch(Exception) { }
            return fallback;
        }
    }

    public static class DailyBriefReader {
        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength=8*1024*1024,RecursionLimit=40 }; }

        public static DailyBrief Parse(string json) {
            var root=Serializer().DeserializeObject(json) as Dictionary<string,object>;
            if(root==null) throw new InvalidDataException("每日总结的内容无法识别。");
            var brief=new DailyBrief {
                Date=Text(root,"date"),
                GeneratedAt=Text(root,"generated_at"),
                Headline=Text(root,"headline"),
                Notes=Text(root,"notes")
            };
            var evidence=Dict(root,"evidence");
            brief.Episodes=Int(evidence,"episodes");
            brief.Agents=Int(evidence,"agents");
            brief.LinearIssues=Int(evidence,"linear_issues");
            brief.Source=Text(evidence,"source");
            brief.Model=Text(evidence,"model");
            foreach(var row in Rows(root,"projects")) {
                var project=new DailyBriefProject { Project=Text(row,"project"),UserAction=Text(row,"user_action") };
                project.Done=Items(row,"done");
                project.Pending=Items(row,"pending");
                // 兼容早期仅含 progress 字段的格式。
                if(project.Done.Count==0 && project.Pending.Count==0) {
                    List<string> legacy=SplitLines(Text(row,"progress"));
                    if(legacy.Count>0) {
                        if(Text(row,"status").Trim().ToLowerInvariant()=="done") project.Done=legacy;
                        else project.Pending=legacy;
                    }
                }
                brief.Projects.Add(project);
            }
            return brief;
        }

        public static string Serialize(DailyBrief brief,bool throughNow) {
            var projects=new List<Dictionary<string,object>>();
            foreach(DailyBriefProject p in brief.Projects) {
                var row=new Dictionary<string,object>();
                row["project"]=p.Project??"";
                row["done"]=p.Done??new List<string>();
                row["pending"]=p.Pending??new List<string>();
                row["user_action"]=p.UserAction??"";
                projects.Add(row);
            }
            var evidence=new Dictionary<string,object>();
            evidence["episodes"]=brief.Episodes;
            evidence["agents"]=brief.Agents;
            evidence["linear_issues"]=brief.LinearIssues;
            evidence["source"]=string.IsNullOrWhiteSpace(brief.Source)?"orca+linear":brief.Source;
            evidence["model"]=brief.Model??"";
            evidence["through_now"]=throughNow;

            var root=new Dictionary<string,object>();
            root["date"]=brief.Date??"";
            root["generated_at"]=brief.GeneratedAt??"";
            root["headline"]=brief.Headline??"";
            root["projects"]=projects;
            root["notes"]=brief.Notes??"";
            root["evidence"]=evidence;
            return Serializer().Serialize(root);
        }

        public static string RenderMarkdown(DailyBrief brief) {
            var lines=new List<string>();
            lines.Add("# "+(brief.Date??""));
            lines.Add("");
            if(!string.IsNullOrWhiteSpace(brief.Headline)) { lines.Add(brief.Headline); lines.Add(""); }
            var done=brief.Projects.Where(p=>p.Done.Count>0).ToList();
            var pending=brief.Projects.Where(p=>p.Pending.Count>0 || !string.IsNullOrWhiteSpace(p.UserAction)).ToList();
            lines.Add("## 已完成");
            if(done.Count>0) {
                foreach(DailyBriefProject item in done) {
                    lines.Add("### "+(string.IsNullOrWhiteSpace(item.Project)?"未标明项目":item.Project));
                    foreach(string line in item.Done) lines.Add("- "+line);
                    lines.Add("");
                }
            } else { lines.Add("- 没有已完成的工作。"); lines.Add(""); }
            lines.Add("## 潜在问题");
            if(pending.Count>0) {
                foreach(DailyBriefProject item in pending) {
                    lines.Add("### "+(string.IsNullOrWhiteSpace(item.Project)?"未标明项目":item.Project));
                    foreach(string line in item.Pending) lines.Add("- "+line);
                    if(!string.IsNullOrWhiteSpace(item.UserAction)) lines.Add("- 需要你做："+item.UserAction);
                    lines.Add("");
                }
            } else { lines.Add("- 没有未完成的事。"); }
            if(!string.IsNullOrWhiteSpace(brief.Notes)) { lines.Add(""); lines.Add("> "+brief.Notes); }
            lines.Add("");
            lines.Add("来源："+(string.IsNullOrWhiteSpace(brief.Source)?"orca+linear":brief.Source)+" · "+brief.Agents+" 个智能体会话，"+brief.LinearIssues+" 条 Linear Issue"+(string.IsNullOrWhiteSpace(brief.Model)?"":" · "+brief.Model));
            return string.Join(Environment.NewLine,lines.ToArray())+Environment.NewLine;
        }

        static Dictionary<string,object> Dict(Dictionary<string,object> source,string key) { object value; if(source==null || !source.TryGetValue(key,out value)) return null; return value as Dictionary<string,object>; }
        static string Text(Dictionary<string,object> source,string key) { object value; if(source==null || !source.TryGetValue(key,out value) || value==null) return ""; return Convert.ToString(value,CultureInfo.InvariantCulture)??""; }
        static int Int(Dictionary<string,object> source,string key) { object value; if(source==null || !source.TryGetValue(key,out value) || value==null) return 0; try { return Convert.ToInt32(value,CultureInfo.InvariantCulture); } catch { return 0; } }
        static List<Dictionary<string,object>> Rows(Dictionary<string,object> source,string key) {
            var result=new List<Dictionary<string,object>>(); object raw; if(source==null || !source.TryGetValue(key,out raw)) return result;
            object[] items=raw as object[]; if(items==null) return result;
            foreach(object item in items) { var row=item as Dictionary<string,object>; if(row!=null) result.Add(row); }
            return result;
        }
        static List<string> Items(Dictionary<string,object> source,string key) {
            var result=new List<string>(); object raw; if(source==null || !source.TryGetValue(key,out raw)) return result;
            object[] items=raw as object[]; if(items==null) return result;
            foreach(object item in items) { string text=Convert.ToString(item,CultureInfo.InvariantCulture); if(!string.IsNullOrWhiteSpace(text)) result.Add(text.Trim()); }
            return result;
        }
        static List<string> SplitLines(string text) {
            var result=new List<string>();
            foreach(string part in Regex.Split(text??"","(?<=[。！？!?；;])\\s*")) {
                string item=part.Trim().TrimEnd('；',';').Trim();
                if(item.Length>0) result.Add(item);
            }
            return result;
        }
    }

    public sealed class DailyBriefStore {
        public string Directory { get; private set; }
        public DailyBrief Today { get; private set; }
        public DailyBrief Yesterday { get; private set; }
        public DailyBriefStore() : this(null) { }
        public DailyBriefStore(string directory) { Directory=string.IsNullOrWhiteSpace(directory)?DefaultDirectory():directory; }
        public static string DefaultDirectory() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ZoeyDesktopNotes","briefs"); }

        public void Load() {
            DateTime now=DateTime.Now;
            Today=Read(Path.Combine(Directory,now.ToString("yyyy-MM-dd")+".today.json"));
            if(Today==null) Today=Read(Path.Combine(Directory,now.ToString("yyyy-MM-dd")+".json"));
            Yesterday=Read(Path.Combine(Directory,now.AddDays(-1).ToString("yyyy-MM-dd")+".json"));
        }

        public void Save(DailyBrief brief,bool today) {
            if(brief==null) throw new ArgumentNullException("brief");
            System.IO.Directory.CreateDirectory(Directory);
            string stem=brief.Date+(today?".today":"");
            string jsonPath=Path.Combine(Directory,stem+".json");
            string mdPath=Path.Combine(Directory,stem+".md");
            NotesStore.WriteAtomic(jsonPath,DailyBriefReader.Serialize(brief,today),false);
            NotesStore.WriteAtomic(mdPath,DailyBriefReader.RenderMarkdown(brief),false);
        }

        public List<DailyBriefDay> Days() {
            var days=new List<DailyBriefDay>();
            if(Today!=null) days.Add(new DailyBriefDay("今日",Today));
            if(Yesterday!=null) days.Add(new DailyBriefDay("昨日",Yesterday));
            return days;
        }

        static DailyBrief Read(string path) {
            try { if(!File.Exists(path)) return null; return DailyBriefReader.Parse(File.ReadAllText(path,Encoding.UTF8)); }
            catch(Exception) { return null; }
        }
    }

    public static class DailyBriefView {
        public static void RenderSummary(StackPanel board,TextBlock status,TextBlock count,DailyBriefStore store) { Render(board,status,count,store,"BriefSummaryRoot","总结",false); }
        public static void RenderIssues(StackPanel board,TextBlock status,TextBlock count,DailyBriefStore store) { Render(board,status,count,store,"BriefIssuesRoot","潜在问题",true); }

        sealed class Card {
            public string Project;
            public List<string> Items;
            public string Action;
            public Card(string project,List<string> items,string action) { Project=project; Items=items; Action=action??""; }
            public int RowCount { get { return Items.Count+(Action.Length>0?1:0); } }
        }

        static void Render(StackPanel board,TextBlock status,TextBlock count,DailyBriefStore store,string rootId,string title,bool issues) {
            board.Children.Clear();
            var root=new StackPanel(); AutomationProperties.SetAutomationId(root,rootId); board.Children.Add(root);
            var days=store.Days(); int total=0,shown=0; string page=issues?"issues":"summary";
            if(days.Count==0) root.Children.Add(Empty("还没有每日总结。将通过 Orca 与 Linear 收集进展并由 Gemini 生成。"));
            Brush muted=board.TryFindResource("MutedBrush") as Brush;
            foreach(DailyBriefDay day in days) {
                List<Card> cards=Cards(day.Brief,issues);
                int rows=0; foreach(Card card in cards) rows+=issues?card.RowCount:1;
                root.Children.Add(DayHeader(day,rows));
                if(cards.Count==0) root.Children.Add(Empty(issues?"这一天没有看出还没做完的事。":"这一天没有已完成的事项。"));
                else foreach(Card card in cards) root.Children.Add(ProjectCard(page,shown++,card,muted));
                if(!issues && !string.IsNullOrWhiteSpace(day.Brief.Notes)) root.Children.Add(Hint(day.Brief.Notes));
                total+=rows;
            }
            if(count!=null) count.Text=total+(issues?" 条待解决":" 个项目");
            if(status!=null) status.Text=Status(store,title);
        }

        static List<Card> Cards(DailyBrief brief,bool issues) {
            var cards=new List<Card>();
            foreach(DailyBriefProject project in brief.Projects) {
                var items=issues?project.Pending:project.Done;
                string action=issues?project.UserAction:"";
                if(items.Count>0 || !string.IsNullOrWhiteSpace(action)) cards.Add(new Card(project.Project,items,action));
            }
            return cards;
        }

        static FrameworkElement DayHeader(DailyBriefDay day,int rows) {
            var panel=new StackPanel { Margin=new Thickness(0,0,0,11) };
            var row=new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            var title=new StackPanel { Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center };
            var mark=new Border { Width=4,Height=16,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,9,0) }; mark.SetResourceReference(Border.BackgroundProperty,"TextBrush"); title.Children.Add(mark);
            title.Children.Add(Text(day.Label,15,"TextBrush",true));
            title.Children.Add(Text(day.Brief.Date,10.5,"MutedBrush",false,new Thickness(9,3,0,0)));
            title.Children.Add(Text(rows.ToString("00"),10.5,"MutedBrush",false,new Thickness(9,3,0,0))); row.Children.Add(title);
            DateTimeOffset? generated=day.Brief.Generated;
            if(generated!=null) { var meta=Text("生成于 "+generated.Value.ToLocalTime().ToString("MM.dd HH:mm"),10,"MutedBrush"); meta.VerticalAlignment=VerticalAlignment.Center; Grid.SetColumn(meta,1); row.Children.Add(meta); }
            panel.Children.Add(row);
            if(!string.IsNullOrWhiteSpace(day.Brief.Headline)) panel.Children.Add(Text(day.Brief.Headline,12,"BodyBrush",false,new Thickness(13,9,0,0)));
            string evidence=EvidenceLine(day.Brief);
            if(evidence.Length>0) panel.Children.Add(Text(evidence,10,"MutedBrush",false,new Thickness(13,7,0,0)));
            return panel;
        }

        static string EvidenceLine(DailyBrief brief) {
            var parts=new List<string>();
            if(brief.Agents>0) parts.Add(brief.Agents+" 个 Orca 会话");
            if(brief.LinearIssues>0) parts.Add(brief.LinearIssues+" 条 Linear");
            if(parts.Count>0) return "来自 "+string.Join(" · ",parts.ToArray());
            if(brief.Episodes>0) return "来自 "+brief.Episodes+" 段对话";
            return "";
        }

        static FrameworkElement ProjectCard(string page,int index,Card item,Brush muted) {
            var card=new Border { CornerRadius=new CornerRadius(8),Padding=new Thickness(15,13,12,12),Margin=new Thickness(0,0,0,8) }; card.SetResourceReference(Border.BackgroundProperty,"SurfaceBrush");
            var stack=new StackPanel(); card.Child=stack;
            var head=new Grid(); head.ColumnDefinitions.Add(new ColumnDefinition()); head.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            string name=string.IsNullOrWhiteSpace(item.Project)?"未标明项目":item.Project;
            var title=Text(name,14,"TextBrush",true); title.VerticalAlignment=VerticalAlignment.Center; head.Children.Add(title);
            var glyph=Text("−",12,"MutedBrush"); glyph.VerticalAlignment=VerticalAlignment.Center; glyph.Margin=new Thickness(8,0,0,0); Grid.SetColumn(glyph,1); head.Children.Add(glyph);
            var toggle=new Button { Content=head,Padding=new Thickness(0),HorizontalContentAlignment=HorizontalAlignment.Stretch };
            AutomationProperties.SetAutomationId(toggle,"BriefToggle-"+page+"-"+index);
            AutomationProperties.SetName(toggle,name+" · 点击收起或展开");
            stack.Children.Add(toggle);
            var body=new StackPanel { Margin=new Thickness(0,7,0,0) };
            AutomationProperties.SetAutomationId(body,"BriefBody-"+page+"-"+index);
            foreach(string line in item.Items) body.Children.Add(Bullet(line,false,muted));
            if(item.Action.Length>0) body.Children.Add(Bullet(item.Action,true,muted));
            stack.Children.Add(body);
            toggle.Click+=(s,e)=> {
                bool show=body.Visibility!=Visibility.Visible;
                body.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                glyph.Text=show?"−":"+";
            };
            return card;
        }

        static FrameworkElement Bullet(string value,bool action,Brush muted) {
            var row=new Grid { Margin=new Thickness(2,7,0,0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            var dot=new System.Windows.Shapes.Ellipse { Width=4,Height=4,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(1,8,9,0) };
            dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,"MutedBrush");
            row.Children.Add(dot);
            var text=new TextBlock { FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=12,TextWrapping=TextWrapping.Wrap,LineHeight=19 };
            text.SetResourceReference(TextBlock.ForegroundProperty,action?"TextBrush":"BodyBrush");
            if(action) { var lead=new Run("需要你做："); if(muted!=null) lead.Foreground=muted; text.Inlines.Add(lead); }
            text.Inlines.Add(new Run(value??""));
            Grid.SetColumn(text,1); row.Children.Add(text);
            return row;
        }

        static string Status(DailyBriefStore store,string title) {
            var stamps=new List<string>();
            if(store.Today!=null && store.Today.Generated!=null) stamps.Add("今日 "+store.Today.Generated.Value.ToLocalTime().ToString("HH:mm"));
            if(store.Yesterday!=null && store.Yesterday.Generated!=null) stamps.Add("昨日 "+store.Yesterday.Generated.Value.ToLocalTime().ToString("MM.dd HH:mm"));
            if(stamps.Count==0) return title+" · 还没有总结记录";
            return title+" · "+string.Join(" · ",stamps.ToArray())+" 生成";
        }

        static FrameworkElement Empty(string message) { return Text(message,11,"MutedBrush",false,new Thickness(0,4,0,12)); }
        static FrameworkElement Hint(string message) { return Text(message,10.5,"MutedBrush",false,new Thickness(13,9,0,12)); }
        static TextBlock Text(string value,double size,string brush,bool bold=false,Thickness? margin=null) {
            var text=new TextBlock { Text=value??"",FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.Wrap,Margin=margin??new Thickness(0) };
            text.SetResourceReference(TextBlock.ForegroundProperty,brush); return text;
        }
    }

    public sealed class DailyBriefEvidence {
        public string Date { get; set; }
        public bool ThroughNow { get; set; }
        public int AgentCount { get; set; }
        public int LinearIssueCount { get; set; }
        public int WorktreeCount { get; set; }
        public List<Dictionary<string,object>> Agents { get; set; }
        public List<Dictionary<string,object>> LinearIssues { get; set; }
        public List<Dictionary<string,object>> Worktrees { get; set; }
        public List<string> Warnings { get; set; }
        public DailyBriefEvidence() {
            Agents=new List<Dictionary<string,object>>();
            LinearIssues=new List<Dictionary<string,object>>();
            Worktrees=new List<Dictionary<string,object>>();
            Warnings=new List<string>();
        }
        public bool IsEmpty { get { return Agents.Count==0 && LinearIssues.Count==0 && Worktrees.Count==0; } }
    }

    public sealed class DailyBriefRunner {
        const string BriefSchemaJson=@"{""type"":""object"",""properties"":{""headline"":{""type"":""string""},""projects"":{""type"":""array"",""items"":{""type"":""object"",""properties"":{""project"":{""type"":""string""},""done"":{""type"":""array"",""items"":{""type"":""string""}},""pending"":{""type"":""array"",""items"":{""type"":""string""}},""user_action"":{""type"":""string""}},""required"":[""project"",""done"",""pending"",""user_action""]}},""notes"":{""type"":""string""}},""required"":[""headline"",""projects"",""notes""]}";
        readonly DailyBriefStore store;
        readonly string configPath;
        readonly string notesPath;

        public DailyBriefRunner(DailyBriefStore store,string configPath=null,string notesPath=null) {
            this.store=store??new DailyBriefStore();
            this.configPath=configPath;
            this.notesPath=notesPath;
        }

        public static bool NeedsToday(DailyBrief brief,DateTime now) {
            if(brief==null) return true;
            if(brief.Projects.Count==0 && string.IsNullOrWhiteSpace(brief.Headline)) return true;
            DateTimeOffset? generated=brief.Generated;
            if(generated==null) return true;
            return now-generated.Value.ToLocalTime().DateTime>=TimeSpan.FromHours(1);
        }

        public static bool NeedsYesterday(DailyBrief brief) {
            if(brief==null) return true;
            return brief.Projects.Count==0 && string.IsNullOrWhiteSpace(brief.Headline);
        }

        public void Generate(bool yesterday,bool today) {
            if(!yesterday && !today) return;
            DailyBriefConfig config=DailyBriefConfig.Load(configPath);
            var orca=new OrcaCli(config.OrcaPath);
            if(!orca.Found) throw new InvalidOperationException("没有找到 Orca 命令行。请先安装并运行 Orca。");
            var agy=new AgyCli(config.AgyPath);
            if(!agy.Found) throw new InvalidOperationException("没有找到 agy 命令行。请确认已安装 Antigravity CLI（agy）。");

            DateTime now=DateTime.Now;
            DateTime todayDate=now.Date;
            DateTime yesterdayDate=todayDate.AddDays(-1);
            CollectedRaw raw=CollectRaw(orca,yesterdayDate);

            if(yesterday) {
                DailyBriefEvidence evidence=FilterDay(raw,yesterdayDate,false,now);
                DailyBrief brief=BuildDayBrief(agy,config,evidence,yesterdayDate,false);
                store.Save(brief,false);
            }
            if(today) {
                DailyBriefEvidence evidence=FilterDay(raw,todayDate,true,now);
                DailyBrief brief=BuildDayBrief(agy,config,evidence,todayDate,true);
                store.Save(brief,true);
            }
        }

        sealed class RawAgent {
            public string SessionId;
            public string PaneKey;
            public string Kind;
            public string AgentType;
            public string State;
            public string Repo;
            public string Workspace;
            public string WorktreeId;
            public string Title;
            public string Prompt;
            public string LastAssistantMessage;
            public string LinkedLinear;
            public long UpdatedAt;
            public long StateStartedAt;
            public List<string> UserRequests=new List<string>();
            public List<string> Conclusions=new List<string>();
        }

        sealed class RawWorktree {
            public string Id;
            public string Repo;
            public string DisplayName;
            public string Branch;
            public string WorkspaceStatus;
            public string Status;
            public string Comment;
            public string LinkedLinear;
            public long LastActivityAt;
        }

        sealed class RawLinearComment {
            public string Body;
            public DateTimeOffset? CreatedAt;
        }

        sealed class RawLinearIssue {
            public string Identifier;
            public string Title;
            public string Description;
            public string StateName;
            public string StateType;
            public string ProjectName;
            public string PriorityLabel;
            public DateTimeOffset? CreatedAt;
            public DateTimeOffset? UpdatedAt;
            public bool OpenStarted;
            public List<RawLinearComment> Comments=new List<RawLinearComment>();
        }

        sealed class CollectedRaw {
            public List<RawAgent> Agents=new List<RawAgent>();
            public List<RawWorktree> Worktrees=new List<RawWorktree>();
            public List<RawLinearIssue> LinearIssues=new List<RawLinearIssue>();
            public List<string> Warnings=new List<string>();
        }

        CollectedRaw CollectRaw(OrcaCli orca,DateTime yesterdayDate) {
            var raw=new CollectedRaw();
            var byPane=new Dictionary<string,RawAgent>(StringComparer.Ordinal);
            var bySession=new Dictionary<string,RawAgent>(StringComparer.Ordinal);

            // 1. Orca worktree ps
            string worktreesJson=null;
            try { worktreesJson=orca.Run("worktree ps --json"); }
            catch(Exception e) { raw.Warnings.Add("Orca worktree 读取失败："+e.Message); }

            if(!string.IsNullOrWhiteSpace(worktreesJson)) {
                var result=OrcaResult(worktreesJson);
                foreach(var wt in Rows(result,"worktrees")) {
                    string id=Str(wt,"worktreeId");
                    if(string.IsNullOrEmpty(id)) id=Str(wt,"id");
                    string repo=Str(wt,"repo");
                    string display=Str(wt,"displayName");
                    string linked=LinkedIssueLabel(wt);
                    raw.Worktrees.Add(new RawWorktree {
                        Id=id,Repo=repo,DisplayName=string.IsNullOrWhiteSpace(display)?repo:display,
                        Branch=Str(wt,"branch"),WorkspaceStatus=Str(wt,"workspaceStatus"),Status=Str(wt,"status"),
                        Comment=Str(wt,"comment"),LinkedLinear=linked,LastActivityAt=Long(wt,"lastActivityAt")
                    });
                    foreach(var a in Rows(wt,"agents")) {
                        string pane=Str(a,"paneKey");
                        var item=new RawAgent {
                            PaneKey=pane,AgentType=Str(a,"agentType"),State=Str(a,"state"),
                            Repo=repo,Workspace=string.IsNullOrWhiteSpace(display)?repo:display,WorktreeId=id,
                            Prompt=Str(a,"prompt"),LastAssistantMessage=Str(a,"lastAssistantMessage"),
                            LinkedLinear=linked,UpdatedAt=Long(a,"updatedAt"),StateStartedAt=Long(a,"stateStartedAt")
                        };
                        raw.Agents.Add(item);
                        if(!string.IsNullOrEmpty(pane) && !byPane.ContainsKey(pane)) byPane[pane]=item;
                    }
                }
            }

            // 2. Orca agent list (补充 structured chat 标题、orcaSessionId 与未出现在 worktree ps 中的会话)
            try {
                string agentsJson=orca.Run("agent list --json");
                var result=OrcaResult(agentsJson);
                foreach(var a in Rows(result,"agents")) {
                    string pane=Str(a,"paneKey");
                    string sid=Str(a,"orcaSessionId");
                    RawAgent target=null;
                    if(!string.IsNullOrEmpty(pane)) byPane.TryGetValue(pane,out target);
                    if(target==null && !string.IsNullOrEmpty(sid)) bySession.TryGetValue(sid,out target);
                    if(target==null) {
                        target=new RawAgent { PaneKey=pane,WorktreeId=Str(a,"worktreeId") };
                        raw.Agents.Add(target);
                        if(!string.IsNullOrEmpty(pane)) byPane[pane]=target;
                    }
                    if(!string.IsNullOrEmpty(sid)) { target.SessionId=sid; bySession[sid]=target; }
                    string kind=Str(a,"kind"); if(!string.IsNullOrEmpty(kind)) target.Kind=kind;
                    string agent=Str(a,"agent"); if(!string.IsNullOrEmpty(agent)) target.AgentType=agent;
                    string state=Str(a,"state"); if(!string.IsNullOrEmpty(state)) target.State=state;
                    string repo=Str(a,"repo"); if(!string.IsNullOrEmpty(repo)) target.Repo=repo;
                    string ws=Str(a,"workspace"); if(!string.IsNullOrEmpty(ws)) target.Workspace=ws;
                    string title=Str(a,"title"); if(!string.IsNullOrEmpty(title)) target.Title=title.Trim();
                    string msg=Str(a,"lastAssistantMessage"); if(!string.IsNullOrEmpty(msg) && string.IsNullOrEmpty(target.LastAssistantMessage)) target.LastAssistantMessage=msg;
                    long updated=Long(a,"updatedAt"); if(updated>target.UpdatedAt) target.UpdatedAt=updated;
                }
            } catch(Exception) { }

            // 3. Orca terminal list (为无 sessionId 的终端智能体补齐标签页标题)
            try {
                string termJson=orca.Run("terminal list --json");
                var result=OrcaResult(termJson);
                var termTitle=new Dictionary<string,string>(StringComparer.Ordinal);
                foreach(var t in Rows(result,"terminals")) {
                    string key=Str(t,"tabId")+":"+Str(t,"leafId");
                    string title=Str(t,"title").Trim();
                    if(key.Length>1 && title.Length>0 && !termTitle.ContainsKey(key)) termTitle[key]=title;
                }
                foreach(RawAgent agent in raw.Agents) {
                    string title;
                    if(string.IsNullOrWhiteSpace(agent.Title) && !string.IsNullOrEmpty(agent.PaneKey) && termTitle.TryGetValue(agent.PaneKey,out title)) agent.Title=title;
                }
            } catch(Exception) { }

            // 4. 对近两日活跃且有 orcaSessionId 的会话调用 orca agent read 提取用户需求与结论
            DateTime windowStart=yesterdayDate;
            int readCount=0;
            foreach(RawAgent agent in raw.Agents.OrderByDescending(a=>Math.Max(a.UpdatedAt,a.StateStartedAt))) {
                if(readCount>=12) break;
                if(string.IsNullOrWhiteSpace(agent.SessionId)) continue;
                DateTime? local=LocalTime(Math.Max(agent.UpdatedAt,agent.StateStartedAt));
                if(local==null || local.Value.Date<windowStart) continue;
                readCount++;
                try {
                    string transcript=orca.Run("agent read --id "+agent.SessionId+" --limit 10 --json");
                    PopulateTranscript(agent,transcript);
                } catch(Exception) { }
            }

            // 5. Linear（优先走 orca linear 命令行）
            string sinceIso=new DateTimeOffset(yesterdayDate,TimeZoneInfo.Local.GetUtcOffset(yesterdayDate)).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
            var issueMap=new Dictionary<string,RawLinearIssue>(StringComparer.OrdinalIgnoreCase);
            bool linearOk=false;
            try {
                string updatedJson=orca.Run("linear list-issues --updated-at "+sinceIso+" --limit 50 --workspace all --json");
                MergeLinearIssues(issueMap,updatedJson,false);
                linearOk=true;
            } catch(Exception e) { raw.Warnings.Add("Orca Linear 读取失败："+e.Message); }

            if(linearOk) {
                try {
                    string startedJson=orca.Run("linear list-issues --state started --limit 30 --workspace all --json");
                    MergeLinearIssues(issueMap,startedJson,true);
                } catch(Exception) { }

                // 为近两日更新的前 8 条 Issue 补读评论（包含 Linear Bot 的完工与进展汇报）
                int commentReads=0;
                foreach(RawLinearIssue issue in issueMap.Values.OrderByDescending(i=>i.UpdatedAt??DateTimeOffset.MinValue)) {
                    if(commentReads>=8) break;
                    if(issue.UpdatedAt==null || issue.UpdatedAt.Value.ToLocalTime().Date<windowStart) continue;
                    commentReads++;
                    try {
                        string detailJson=orca.Run("linear issue "+issue.Identifier+" --comments --json");
                        PopulateIssueComments(issue,detailJson);
                    } catch(Exception) { }
                }
            } else if(!string.IsNullOrWhiteSpace(notesPath)) {
                // 若 Orca 未连接 Linear 但本机保存了个人 API Key，则兜底读取一次。
                try {
                    string key=new LinearConnectionStore(notesPath).ReadKey();
                    if(!string.IsNullOrWhiteSpace(key)) {
                        LinearSnapshot snap=new LinearApiClient(key).LoadAsync().GetAwaiter().GetResult();
                        foreach(LinearIssueItem item in snap.Issues) {
                            if(string.IsNullOrWhiteSpace(item.Identifier)) continue;
                            DateTimeOffset updated;
                            DateTimeOffset? parsed=DateTimeOffset.TryParse(item.UpdatedAt,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out updated)?(DateTimeOffset?)updated:null;
                            issueMap[item.Identifier]=new RawLinearIssue {
                                Identifier=item.Identifier,Title=item.Title,Description=item.Description,
                                StateName=item.StateName,StateType=item.StateType,ProjectName=item.ProjectName,
                                UpdatedAt=parsed,OpenStarted=string.Equals(item.StateType,"started",StringComparison.OrdinalIgnoreCase)
                            };
                        }
                    }
                } catch(Exception) { }
            }

            raw.LinearIssues.AddRange(issueMap.Values);
            return raw;
        }

        static void PopulateTranscript(RawAgent agent,string json) {
            var result=OrcaResult(json);
            var users=new List<string>();
            var assistants=new List<string>();
            foreach(var entry in Rows(result,"entries")) {
                if(Str(entry,"kind")!="message") continue;
                string role=Str(entry,"role").ToLowerInvariant();
                string text=Str(entry,"text").Trim();
                if(text.Length==0) continue;
                if(role=="user") {
                    string clean=CleanUserPrompt(text);
                    if(clean.Length>0) users.Add(Clip(clean,280));
                } else if(role=="assistant") {
                    assistants.Add(Clip(text,380));
                }
            }
            if(users.Count>4) users=users.Skip(users.Count-4).ToList();
            if(assistants.Count>2) assistants=assistants.Skip(assistants.Count-2).ToList();
            agent.UserRequests.AddRange(users);
            agent.Conclusions.AddRange(assistants);
        }

        static string CleanUserPrompt(string text) {
            int taskIdx=text.IndexOf("=== TASK ===",StringComparison.Ordinal);
            if(taskIdx>=0) text=text.Substring(taskIdx+12).Trim();
            return text.Trim();
        }

        static void MergeLinearIssues(Dictionary<string,RawLinearIssue> map,string json,bool markStarted) {
            var result=OrcaResult(json);
            foreach(var row in Rows(result,"issues")) {
                string id=Str(row,"identifier").Trim();
                if(id.Length==0) continue;
                RawLinearIssue issue;
                if(!map.TryGetValue(id,out issue)) { issue=new RawLinearIssue { Identifier=id }; map[id]=issue; }
                issue.Title=Str(row,"title");
                issue.Description=Str(row,"description");
                var state=Dict(row,"state");
                issue.StateName=state==null?"":Str(state,"name");
                issue.StateType=state==null?"":Str(state,"type");
                var project=Dict(row,"project");
                issue.ProjectName=project==null?"":Str(project,"name");
                issue.PriorityLabel=Str(row,"priorityLabel");
                issue.CreatedAt=ParseIso(Str(row,"createdAt"));
                issue.UpdatedAt=ParseIso(Str(row,"updatedAt"));
                string stateType=(issue.StateType??"").Trim().ToLowerInvariant();
                bool closed=stateType=="completed" || stateType=="canceled" || stateType=="cancelled";
                if(!closed && (stateType=="started" || (markStarted && stateType.Length==0))) issue.OpenStarted=true;
            }
        }

        static void PopulateIssueComments(RawLinearIssue issue,string json) {
            var result=OrcaResult(json);
            foreach(var row in Rows(result,"comments")) {
                string body=Str(row,"body").Trim();
                if(body.Length==0) continue;
                if(body.IndexOf("This thread is for an agent session with orca",StringComparison.OrdinalIgnoreCase)>=0) continue;
                string compact=Regex.Replace(body,@"\s+"," ").Trim();
                if(compact.Length<8 || compact=="**Linear Bot** Done." || compact=="Done.") continue;
                issue.Comments.Add(new RawLinearComment { Body=Clip(body,320),CreatedAt=ParseIso(Str(row,"createdAt")) });
            }
        }

        static DailyBriefEvidence FilterDay(CollectedRaw raw,DateTime day,bool throughNow,DateTime now) {
            var evidence=new DailyBriefEvidence { Date=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture),ThroughNow=throughNow };
            foreach(string w in raw.Warnings) evidence.Warnings.Add(w);

            var representedWorktrees=new HashSet<string>(StringComparer.Ordinal);
            foreach(RawAgent agent in raw.Agents.OrderByDescending(a=>Math.Max(a.UpdatedAt,a.StateStartedAt))) {
                long stamp=Math.Max(agent.UpdatedAt,agent.StateStartedAt);
                DateTime? local=LocalTime(stamp);
                bool onDay=local!=null && local.Value.Date==day.Date;
                bool activeNow=throughNow && (agent.State=="working" || agent.State=="waiting" || agent.State=="blocked") && (local==null || (now-local.Value).TotalDays<=7);
                if(!onDay && !activeNow) continue;
                if(evidence.Agents.Count>=18) break;

                string project=!string.IsNullOrWhiteSpace(agent.Repo)?agent.Repo:(!string.IsNullOrWhiteSpace(agent.Workspace)?agent.Workspace:agent.Title);
                var row=new Dictionary<string,object>();
                row["project"]=project??"未标明项目";
                row["title"]=Clip(agent.Title,120);
                row["agent"]=agent.AgentType??"";
                row["state"]=agent.State??"";
                if(!string.IsNullOrWhiteSpace(agent.LinkedLinear)) row["linear"]=agent.LinkedLinear;
                if(local!=null) row["updated"]=local.Value.ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);

                var requests=new List<string>(agent.UserRequests);
                if(requests.Count==0 && !string.IsNullOrWhiteSpace(agent.Prompt)) requests.Add(Clip(CleanUserPrompt(agent.Prompt),280));
                if(requests.Count>0) row["user_requests"]=requests;

                var conclusions=new List<string>(agent.Conclusions);
                if(conclusions.Count==0 && !string.IsNullOrWhiteSpace(agent.LastAssistantMessage)) conclusions.Add(Clip(agent.LastAssistantMessage,380));
                if(conclusions.Count>0) row["conclusions"]=conclusions;

                evidence.Agents.Add(row);
                if(!string.IsNullOrEmpty(agent.WorktreeId)) representedWorktrees.Add(agent.WorktreeId);
            }

            foreach(RawWorktree wt in raw.Worktrees.OrderByDescending(w=>w.LastActivityAt)) {
                if(evidence.Worktrees.Count>=8) break;
                if(!string.IsNullOrEmpty(wt.Id) && representedWorktrees.Contains(wt.Id)) continue;
                DateTime? local=LocalTime(wt.LastActivityAt);
                if(local==null || local.Value.Date!=day.Date) continue;
                var row=new Dictionary<string,object>();
                row["project"]=string.IsNullOrWhiteSpace(wt.Repo)?wt.DisplayName:wt.Repo;
                row["workspace"]=wt.DisplayName??"";
                if(!string.IsNullOrWhiteSpace(wt.Branch)) row["branch"]=wt.Branch;
                if(!string.IsNullOrWhiteSpace(wt.WorkspaceStatus)) row["status"]=wt.WorkspaceStatus;
                if(!string.IsNullOrWhiteSpace(wt.LinkedLinear)) row["linear"]=wt.LinkedLinear;
                if(!string.IsNullOrWhiteSpace(wt.Comment)) row["comment"]=Clip(wt.Comment,200);
                evidence.Worktrees.Add(row);
            }

            foreach(RawLinearIssue issue in raw.LinearIssues.OrderByDescending(i=>i.UpdatedAt??DateTimeOffset.MinValue)) {
                bool updatedOnDay=issue.UpdatedAt!=null && issue.UpdatedAt.Value.ToLocalTime().Date==day.Date;
                bool createdOnDay=issue.CreatedAt!=null && issue.CreatedAt.Value.ToLocalTime().Date==day.Date;
                bool dayComment=issue.Comments.Any(c=>c.CreatedAt!=null && c.CreatedAt.Value.ToLocalTime().Date==day.Date);
                bool activeToday=throughNow && issue.OpenStarted;
                if(!updatedOnDay && !createdOnDay && !dayComment && !activeToday) continue;
                if(evidence.LinearIssues.Count>=20) break;

                var row=new Dictionary<string,object>();
                row["id"]=issue.Identifier;
                row["project"]=string.IsNullOrWhiteSpace(issue.ProjectName)?"无项目":issue.ProjectName;
                row["title"]=Clip(issue.Title,140);
                row["state"]=issue.StateName??"";
                row["state_type"]=issue.StateType??"";
                if(issue.UpdatedAt!=null) row["updated"]=issue.UpdatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
                if(!string.IsNullOrWhiteSpace(issue.Description)) row["description"]=Clip(issue.Description,220);

                var comments=issue.Comments
                    .Where(c=>c.CreatedAt==null || c.CreatedAt.Value.ToLocalTime().Date==day.Date)
                    .OrderByDescending(c=>c.CreatedAt??DateTimeOffset.MinValue)
                    .Take(3)
                    .Select(c=>c.Body)
                    .ToList();
                if(comments.Count>0) row["comments"]=comments;
                evidence.LinearIssues.Add(row);
            }

            evidence.AgentCount=evidence.Agents.Count;
            evidence.LinearIssueCount=evidence.LinearIssues.Count;
            evidence.WorktreeCount=evidence.Worktrees.Count;
            return evidence;
        }

        DailyBrief BuildDayBrief(AgyCli agy,DailyBriefConfig config,DailyBriefEvidence evidence,DateTime day,bool throughNow) {
            string dateText=day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            string generatedAt=DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'",CultureInfo.InvariantCulture);
            if(evidence.IsEmpty) {
                return new DailyBrief {
                    Date=dateText,GeneratedAt=generatedAt,
                    Headline="这一天没有找到来自 Orca 或 Linear 的工作记录。",
                    Notes=evidence.Warnings.Count>0?string.Join("；",evidence.Warnings.ToArray()):"未调用模型。",
                    Episodes=0,Agents=0,LinearIssues=0,Source="orca+linear",Model=config.Model
                };
            }

            string prompt=BuildPrompt(evidence);
            string workDir=AgyCli.DefaultWorkDirectory();
            string schemaPath=EnsureSchemaFile(workDir);
            AgyRunResult run=agy.Run(config.Model,prompt,workDir,config.TimeoutSeconds,schemaPath,null,false,false,null,null);
            if(run.Error!=null) throw new InvalidOperationException(run.Error);
            var obj=AgyCli.ExtractJsonObject(run);
            if(obj==null) throw new InvalidDataException("Gemini 返回的总结不是有效 JSON。");
            return NormalizeBrief(obj,dateText,generatedAt,evidence,config.Model);
        }

        public static string BuildPrompt(DailyBriefEvidence evidence) {
            var payload=new Dictionary<string,object>();
            payload["date"]=evidence.Date;
            payload["through_now"]=evidence.ThroughNow;
            payload["orca_agents"]=evidence.Agents;
            if(evidence.Worktrees.Count>0) payload["orca_worktrees"]=evidence.Worktrees;
            payload["linear_issues"]=evidence.LinearIssues;
            if(evidence.Warnings.Count>0) payload["warnings"]=evidence.Warnings;

            string json=new JavaScriptSerializer { MaxJsonLength=8*1024*1024 }.Serialize(payload);
            // 保护 Windows 命令行长度上限（32K），超出时截断尾部字段。
            if(json.Length>18000) json=json.Substring(0,18000)+"…(truncated)";

            string window=evidence.ThroughNow?"今天从零点到现在（部分工作可能仍在进行中）":"这一整天";
            var sb=new StringBuilder();
            sb.AppendLine("不要调用任何工具，也不要读写任何文件，直接根据下面提供的 Orca 智能体会话和 Linear Issue 证据输出 JSON。");
            sb.AppendLine("你正在为用户撰写"+window+"（"+evidence.Date+"）的工作总结与待办事项。读者就是用户本人，请用自然、直接、有人味的简体中文表达。");
            sb.AppendLine();
            sb.AppendLine("规则：");
            sb.AppendLine("- 按项目分组（最多 6 个项目）。项目名优先采用清晰的项目名或仓库名，忽略纯调度日志（如 Linear Bot 自身的派发通知，除非它包含具体项目的进展或需要用户决策的事项，应归入对应项目）。");
            sb.AppendLine("- 日期用“当日”或具体日期指代。");
            sb.AppendLine("- 用用户自己的业务/任务语言，不要堆砌实现细节（如 PID、命令行、文件路径、报错堆栈、内部 ID、模型指标等），除非用户明确关注该数字。");
            sb.AppendLine("- done：1-5 条简短事项，只写当日已经完成的需求或 Issue（可结合 Orca 会话结论与 Linear 状态/评论判断）。");
            sb.AppendLine("- pending：1-5 条简短事项，只写尚未完成、仍在推进或待解决的需求。不要把已完成事项重复写在这里。");
            sb.AppendLine("- user_action：留空，除非必须用户本人做决定或动手才能解除阻塞；此时写一句简短明确的话。");
            sb.AppendLine("- 不要把智能体自己遇到的内部技术小故障列成用户问题；不要编造证据里没有的工作。");
            sb.AppendLine();
            sb.AppendLine("严格只返回以下 JSON 对象：");
            sb.AppendLine("{\"headline\":\"一句话自然概括当日完成了什么、还卡在什么\",\"projects\":[{\"project\":\"项目名\",\"done\":[\"已完成事项\"],\"pending\":[\"尚未完成事项\"],\"user_action\":\"需要用户做的事，没有则留空\"}],\"notes\":\"若证据偏薄或有来源缺失则一句说明，否则留空\"}");
            sb.AppendLine();
            sb.AppendLine("EVIDENCE:");
            sb.Append(json);
            return sb.ToString();
        }

        static DailyBrief NormalizeBrief(Dictionary<string,object> obj,string dateText,string generatedAt,DailyBriefEvidence evidence,string model) {
            var brief=new DailyBrief {
                Date=dateText,
                GeneratedAt=generatedAt,
                Headline=Str(obj,"headline").Trim(),
                Notes=Str(obj,"notes").Trim(),
                Episodes=evidence.AgentCount+evidence.LinearIssueCount,
                Agents=evidence.AgentCount,
                LinearIssues=evidence.LinearIssueCount,
                Source="orca+linear",
                Model=model??AgyCli.DefaultModel
            };
            foreach(var row in Rows(obj,"projects")) {
                var project=new DailyBriefProject {
                    Project=Str(row,"project").Trim(),
                    Done=ClipItems(row,"done"),
                    Pending=ClipItems(row,"pending"),
                    UserAction=Clip(Str(row,"user_action"),160)
                };
                if(project.Project.Length>0 || project.Done.Count>0 || project.Pending.Count>0 || project.UserAction.Length>0) {
                    brief.Projects.Add(project);
                }
                if(brief.Projects.Count>=6) break;
            }
            if(string.IsNullOrWhiteSpace(brief.Notes) && evidence.Warnings.Count>0) {
                brief.Notes=string.Join("；",evidence.Warnings.ToArray());
            }
            return brief;
        }

        static string EnsureSchemaFile(string workDir) {
            try {
                Directory.CreateDirectory(workDir);
                string path=Path.Combine(workDir,"brief-schema.json");
                if(!File.Exists(path) || File.ReadAllText(path,Encoding.UTF8)!=BriefSchemaJson) {
                    File.WriteAllText(path,BriefSchemaJson,new UTF8Encoding(false));
                }
                return path;
            } catch(Exception) { return null; }
        }

        static string LinkedIssueLabel(Dictionary<string,object> worktree) {
            var linear=Dict(worktree,"linkedLinearIssue");
            if(linear==null) return "";
            string id=Str(linear,"identifier");
            string title=Str(linear,"title");
            if(string.IsNullOrEmpty(id)) return title;
            return string.IsNullOrEmpty(title)?id:id+" "+Clip(title,60);
        }

        static List<string> ClipItems(Dictionary<string,object> source,string key) {
            var list=new List<string>();
            object raw;
            if(source==null || !source.TryGetValue(key,out raw) || raw==null) return list;
            object[] items=raw as object[];
            if(items!=null) {
                foreach(object item in items) {
                    string text=Clip(Convert.ToString(item,CultureInfo.InvariantCulture),120);
                    if(text.Length>0) list.Add(text);
                    if(list.Count>=6) break;
                }
            }
            return list;
        }

        static string Clip(string value,int max) {
            string text=Regex.Replace((value??"").Replace("\r"," ").Replace("\n"," "),@"\s+"," ").Trim();
            if(text.Length<=max) return text;
            return text.Substring(0,Math.Max(1,max-1)).TrimEnd()+"…";
        }

        static DateTime? LocalTime(long unixMs) {
            if(unixMs<=0) return null;
            try { return DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().DateTime; }
            catch(Exception) { return null; }
        }

        static DateTimeOffset? ParseIso(string value) {
            DateTimeOffset dt;
            if(string.IsNullOrWhiteSpace(value)) return null;
            return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out dt)?(DateTimeOffset?)dt:null;
        }

        static JavaScriptSerializer Serializer() { return new JavaScriptSerializer { MaxJsonLength=32*1024*1024,RecursionLimit=80 }; }
        static Dictionary<string,object> OrcaResult(string json) {
            if(string.IsNullOrWhiteSpace(json)) return null;
            var root=Serializer().DeserializeObject(json.Trim().TrimStart('\uFEFF')) as Dictionary<string,object>;
            if(root==null) return null;
            var result=Dict(root,"result");
            if(result==null) {
                var error=Dict(root,"error");
                string message=error==null?Str(root,"error"):Str(error,"message");
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)?"Orca 命令返回错误。":message);
            }
            return result;
        }
        static Dictionary<string,object> Dict(Dictionary<string,object> source,string key) { object value; return source!=null && source.TryGetValue(key,out value)?value as Dictionary<string,object>:null; }
        static string Str(Dictionary<string,object> source,string key) { object value; return source!=null && source.TryGetValue(key,out value) && value!=null?Convert.ToString(value,CultureInfo.InvariantCulture)??"":""; }
        static long Long(Dictionary<string,object> source,string key) { object value; if(source==null || !source.TryGetValue(key,out value) || value==null) return 0; try { return Convert.ToInt64(value,CultureInfo.InvariantCulture); } catch { return 0; } }
        static List<Dictionary<string,object>> Rows(Dictionary<string,object> source,string key) {
            var result=new List<Dictionary<string,object>>(); object raw;
            if(source==null || !source.TryGetValue(key,out raw) || raw==null) return result;
            object[] items=raw as object[]; if(items==null) return result;
            foreach(object item in items) { var row=item as Dictionary<string,object>; if(row!=null) result.Add(row); }
            return result;
        }
    }

    public sealed class DailyBriefIntegration {
        readonly NotesWindow window;
        readonly DailyBriefStore briefs;
        readonly DailyBriefRunner runner;
        readonly Grid root;
        readonly StackPanel board;
        readonly TextBlock status;
        readonly TextBlock count;
        Button notesButton,linearButton,summaryButton,issuesButton;
        string page,rendered;
        bool generating;

        DailyBriefIntegration(NotesWindow notesWindow,DailyBriefStore store,DailyBriefRunner generator) {
            window=notesWindow; briefs=store; runner=generator;
            root=Private<Grid>(notesWindow,"root"); board=Private<StackPanel>(notesWindow,"board"); status=Private<TextBlock>(notesWindow,"status"); count=Private<TextBlock>(notesWindow,"count");
        }

        public static DailyBriefIntegration Current { get; private set; }

        public static void Attach(NotesWindow window,DailyBriefStore briefs,DailyBriefRunner runner) {
            var integration=new DailyBriefIntegration(window,briefs,runner); Current=integration; integration.Install();
        }

        public void Leave() {
            if(page==null) return;
            LeavePage();
        }

        static T Private<T>(object owner,string name) where T:class {
            FieldInfo field=owner.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic);
            if(field==null) throw new MissingFieldException(owner.GetType().FullName,name);
            return field.GetValue(owner) as T;
        }

        void Install() {
            var tools=Toolbar(root); if(tools==null) return;
            summaryButton=IconButton(StrokeIcon("M3.2,4.1 H12.8 M3.2,8 H12.8 M3.2,11.9 H8.4"),"总结 · 右键重新生成","SummarySource",()=>ShowPage("summary",false));
            summaryButton.MouseRightButtonUp+=(s,e)=> { ShowPage("summary",true); e.Handled=true; };
            issuesButton=IconButton(StrokeIcon("M8,2.9 L14.3,13.4 H1.7 Z M8,6.6 V9.7 M8,11.5 V11.6"),"潜在问题 · 右键重新生成","IssuesSource",()=>ShowPage("issues",false));
            issuesButton.MouseRightButtonUp+=(s,e)=> { ShowPage("issues",true); e.Handled=true; };
            int at=Index(tools,"LinearSource"); at=at<0?tools.Children.Count:at+1;
            tools.Children.Insert(at,summaryButton); tools.Children.Insert(at+1,issuesButton);
            notesButton=FindButton(root,"NotesSource"); if(notesButton!=null) notesButton.Click+=(s,e)=>ReturnToBoard();
            linearButton=FindButton(root,"LinearSource"); if(linearButton!=null) linearButton.Click+=(s,e)=>LeavePage();
            var settings=FindButton(root,"Settings"); if(settings!=null) settings.Click+=(s,e)=>ReturnToBoard();
        }

        void ShowPage(string which,bool forceRegenerate) {
            if(which==null) return;
            LeaveLinearMode();
            briefs.Load(); page=which;
            Highlight(summaryButton,which=="summary"); Highlight(issuesButton,which=="issues");
            Highlight(notesButton,false); Highlight(linearButton,false);
            window.SetHeading(which=="summary"?"总结":"潜在问题");
            window.PreserveStatusOnSave=true;
            if(rendered==which) Render(which);
            else { CardFlip.Run(root,board,()=>Render(which),true); rendered=which; }
            Generate(forceRegenerate);
        }

        // 先立即显示本地缓存；缺失、过期或右键强制刷新时，后台通过 Orca + Linear + Gemini 生成。
        void Generate(bool force) {
            if(generating || runner==null) return;
            bool yesterday=force || DailyBriefRunner.NeedsYesterday(briefs.Yesterday);
            bool today=force || DailyBriefRunner.NeedsToday(briefs.Today,DateTime.Now);
            if(!yesterday && !today) return;
            generating=true;
            status.Text="正在从 Orca 与 Linear 汇总并用 Gemini 生成…";
            var worker=new Thread(()=> {
                string error=null;
                try { runner.Generate(yesterday,today); } catch(Exception e) { error=e.Message; }
                window.Dispatcher.BeginInvoke(new Action(()=> {
                    generating=false;
                    briefs.Load();
                    if(page==null) return;
                    Render(page);
                    if(error!=null) status.Text="生成失败："+error;
                }));
            });
            worker.IsBackground=true; worker.Start();
        }

        void Render(string which) {
            if(which=="summary") DailyBriefView.RenderSummary(board,status,count,briefs);
            else DailyBriefView.RenderIssues(board,status,count,briefs);
        }

        void ReturnToBoard() {
            if(page==null) return;
            LeavePage(); window.PreserveStatusOnSave=false; status.Text="保存在此电脑"; window.SetHeading("便签"); window.RenderBoard();
        }

        void LeavePage() {
            if(page==null) return;
            page=null; rendered=null;
            Highlight(summaryButton,false); Highlight(issuesButton,false);
        }

        void LeaveLinearMode() {
            object integration=window.Tag; if(integration==null) return;
            FieldInfo field=integration.GetType().GetField("linearMode",BindingFlags.Instance|BindingFlags.NonPublic);
            if(field==null || !(bool)field.GetValue(integration)) return;
            field.SetValue(integration,false);
            MethodInfo action=integration.GetType().GetMethod("SetModeButtons",BindingFlags.Instance|BindingFlags.NonPublic);
            if(action!=null) action.Invoke(integration,null);
        }

        static void Highlight(Button button,bool active) { if(button!=null) button.SetResourceReference(Control.BackgroundProperty,active?"SelectionBrush":"CanvasBrush"); }

        static System.Windows.Shapes.Path StrokeIcon(string geometry) {
            var path=new System.Windows.Shapes.Path { Data=Geometry.Parse(geometry),StrokeThickness=1.45,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Stretch=Stretch.Uniform,Width=16,Height=16,SnapsToDevicePixels=true,IsHitTestVisible=false };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"TextBrush");
            RenderOptions.SetEdgeMode(path,EdgeMode.Unspecified);
            return path;
        }

        Button IconButton(UIElement icon,string label,string id,Action action) {
            var button=new Button { Width=32,Height=32,Padding=new Thickness(6),ToolTip=label,Content=icon };
            AutomationProperties.SetAutomationId(button,id); AutomationProperties.SetName(button,label);
            button.Click+=(s,e)=>action(); return button;
        }

        static int Index(StackPanel tools,string id) {
            for(int i=0;i<tools.Children.Count;i++) { var button=tools.Children[i] as Button; if(button!=null && AutomationProperties.GetAutomationId(button)==id) return i; }
            return -1;
        }

        static StackPanel Toolbar(DependencyObject node) {
            var pin=FindButton(node,"Pin");
            return pin==null?null:VisualTreeHelper.GetParent(pin) as StackPanel;
        }

        static Button FindButton(DependencyObject node,string id) {
            if(node==null) return null;
            var button=node as Button;
            if(button!=null && AutomationProperties.GetAutomationId(button)==id) return button;
            int children=VisualTreeHelper.GetChildrenCount(node);
            for(int i=0;i<children;i++) { var found=FindButton(VisualTreeHelper.GetChild(node,i),id); if(found!=null) return found; }
            return null;
        }
    }
}
