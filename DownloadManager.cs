using System;
using System.IO;
using System.Drawing;
using System.Text;
using System.Web.Script.Serialization;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
partial class DownloadManager : Form {
    readonly TextBox url = new TextBox(), folder = new TextBox();
    readonly ListView queue = new ListView();
    readonly Label status = new Label();
    readonly Button stop = new RoundedButton(), retry = new RoundedButton();
    Process worker;
    ListViewItem active;
    bool stopping, closing;
    readonly string engine = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"aria2c.exe");

    [STAThread] static void Main(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args.Length > 0 && args[0].StartsWith("chrome-extension://", StringComparison.Ordinal)) {
            RunEdgeTransfer();
        } else Application.Run(new DownloadManager());
    }
    readonly TextBox log = new TextBox { Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Vertical, Dock=DockStyle.Fill };
    Button edgeButton;
    long expectedBytes;
    string referer;
    string browserAgent;
    void Log(string message) {
        if(log.TextLength>100000) log.Text=log.Text.Substring(50000);
        log.AppendText(DateTime.Now.ToString("HH:mm:ss")+"  "+message+Environment.NewLine);
    }
    static string ValidateOutput(string path,long expected) {
        try {
            long size=new FileInfo(path).Length;
            if(expected>0 && size!=expected)
                return "Edge expected "+expected+" bytes. Server delivered "+size+" bytes.";
            if(Path.GetExtension(path).Equals(".zip",StringComparison.OrdinalIgnoreCase)) {
                using(var archive=System.IO.Compression.ZipFile.OpenRead(path)) {
                    var count=archive.Entries.Count;
                }
            }
            return null;
        } catch(Exception ex) { return "File verification failed: "+ex.Message; }
    }
    readonly CheckBox ipv4Only = new CheckBox { Text="IPv4 only", AutoSize=true };
    bool edgeTransfer;
    string edgeResult = "edge";
    static void RunEdgeTransfer() {
        var json = new JavaScriptSerializer();
        string result = "edge";
        try {
            var reader = new BinaryReader(Console.OpenStandardInput());
            int length = reader.ReadInt32();
            if (length < 1 || length > 65536) throw new InvalidDataException();
            var request = json.Deserialize<System.Collections.Generic.Dictionary<string,string>>(
                Encoding.UTF8.GetString(reader.ReadBytes(length)));
            Uri link;
            if (!Uri.TryCreate(request["url"], UriKind.Absolute, out link) ||
                (link.Scheme != "https" && link.Scheme != "http")) throw new InvalidDataException();
            using (var form = new DownloadManager()) {
                form.edgeTransfer = true;
                string value;
                if(request.TryGetValue("size",out value)) long.TryParse(value,out form.expectedBytes);
                if(request.TryGetValue("userAgent",out value) && value.Length<512 && Regex.IsMatch(value,@"\A[A-Za-z0-9 /().;,_+-]+\z")) form.browserAgent=value;
                Uri refUri;
                if(request.TryGetValue("referrer",out value) && Uri.TryCreate(value,UriKind.Absolute,out refUri) &&
                    (refUri.Scheme=="https" || refUri.Scheme=="http")) form.referer=refUri.AbsoluteUri;
                form.Text = "AriaDock — Download from Microsoft Edge";
                form.url.Text = link.AbsoluteUri;
                form.url.ReadOnly = true;
                form.status.Text = "Choose Download with manager or Continue in Edge.";
                form.TopMost = true;
                Application.Run(form);
                result = form.edgeResult;
            }
        } catch (Exception) { result = "edge"; }
        var bytes = Encoding.UTF8.GetBytes(json.Serialize(new { result = result }));
        using (var writer = new BinaryWriter(Console.OpenStandardOutput())) {
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }
    Label Caption(string value) {
        return new Label { Text=value, AutoSize=true, Anchor=AnchorStyles.Left };
    }
    // These monochrome symbols use the existing button font and scale with its label.
    static void LabelButton(Button button,string label) {
        var rounded=(RoundedButton)button;
        switch(label) {
            case "Pause": rounded.IconName="pause"; break;
            case "Resume": rounded.IconName="resume"; break;
            case "Open file": rounded.IconName="openfile"; break;
            case "Options": rounded.IconName="options"; break;
            case "Browse...": case "Open folder": rounded.IconName="browse"; break;
            case "Add download": case "Use manager": rounded.IconName="adddownload"; break;
            default: rounded.IconName=null; break;
        }
        rounded.UpdateIcon();
        string symbol;
        switch(label) {
            case "Add download": case "Use manager": symbol="↓"; break;
            case "Continue in Edge": symbol="↗"; break;
            case "Done": case "Apply": symbol="✓"; break;
            case "Options": symbol="⚙"; break;
            case "Pause": case "Stop": symbol="■"; break;
            case "Resume": case "Retry": case "Reset defaults": symbol="↻"; break;
            case "Browse...": case "Open folder": symbol="▱"; break;
            case "Open file": symbol="▤"; break;
            case "List files...": symbol="☰"; break;
            case "Version": symbol="ⓘ"; break;
            case "Option help": symbol="ⓘ"; break;
            default: symbol=""; break;
        }
        button.AccessibleName=label;
        button.Text=rounded.IconName!=null || symbol.Length==0?label:symbol+"  "+label;
    }
    static void StyleButton(Button b) {
        b.FlatStyle=FlatStyle.Flat;
        b.FlatAppearance.BorderSize=0;
        b.BackColor=Color.FromArgb(229,235,245);
        b.ForeColor=Color.FromArgb(39,62,98);
        b.Cursor=Cursors.Hand;
        b.Padding=new Padding(7,0,7,0);
    }
    Button ActionButton(string label, EventHandler click) {
        var button = new RoundedButton { Text=label, AutoSize=true, Dock=DockStyle.Fill };
        StyleButton(button); LabelButton(button,label);
        button.Click += click;
        return button;
    }
    static readonly Icon AppIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    DownloadManager() {
        Icon=AppIcon;
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        Text="AriaDock"; ClientSize=new Size(980,730);
        MinimumSize=new Size(720,620); StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Segoe UI",10); BackColor=Color.FromArgb(246,248,252); ForeColor=Color.FromArgb(28,40,61);
        var layout=new TableLayoutPanel { Dock=DockStyle.Fill, Padding=new Padding(26,12,26,22), ColumnCount=3, RowCount=8 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,275));
        foreach(int h in new int[]{74,44,44,58}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,162));
        Controls.Add(layout);
        var console=new Panel { Dock=DockStyle.Fill, Padding=new Padding(12,9,8,9), BackColor=Color.FromArgb(27,35,54) };
        log.BorderStyle=BorderStyle.None; log.BackColor=console.BackColor; log.ForeColor=Color.FromArgb(214,225,247);
        log.Font=new Font("Consolas",9); console.Controls.Add(log);
        var toggleLog=ActionButton("Hide activity log",delegate { });
        toggleLog.Dock=DockStyle.None; toggleLog.Anchor=AnchorStyles.Left;
        toggleLog.Click+=delegate {
            bool show=!console.Visible;
            layout.SuspendLayout();
            console.Visible=show; layout.RowStyles[7].Height=show?layout.LogicalToDeviceUnits(162):0;
            toggleLog.Text=show?"▾  Hide activity log":"▸  Show activity log";
            toggleLog.AccessibleName=show?"Hide activity log":"Show activity log";
            layout.ResumeLayout(true);
        };
        toggleLog.Text="▾  Hide activity log";
        layout.Controls.Add(toggleLog,0,6); layout.SetColumnSpan(toggleLog,3);
        layout.Controls.Add(console,0,7); layout.SetColumnSpan(console,3);
        Log("AriaDock ready. Live transfer log started.");
        var title=Caption("AriaDock"); title.Font=new Font("Segoe UI Semibold",24);
        layout.Controls.Add(title,0,0); layout.SetColumnSpan(title,2);
        layout.Controls.Add(Caption("Source"),0,1); layout.Controls.Add(url,1,1);
        url.Anchor=folder.Anchor=AnchorStyles.Left|AnchorStyles.Right;
        var add=ActionButton("Add download",delegate { AddDownload(); });
        add.BackColor=Color.FromArgb(51,78,174); add.ForeColor=Color.White; add.FlatStyle=FlatStyle.Flat;
        layout.Controls.Add(add,2,1); AcceptButton=add;
        FlowLayoutPanel toolsRow=null;
        var useEdge=edgeButton=ActionButton("Continue in Edge",delegate { Close(); });
        Shown+=delegate {
            if (!edgeTransfer) return;
            LabelButton(add,"Use manager");
            layout.Controls.Remove(toolsRow); layout.Controls.Add(useEdge,2,0);
        };
        layout.Controls.Add(Caption("Save to"),0,2); layout.Controls.Add(folder,1,2);
        folder.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        layout.Controls.Add(ActionButton("Browse...",delegate {
            using(var dialog=new FolderBrowserDialog()) { dialog.SelectedPath=folder.Text; if(dialog.ShowDialog(this)==DialogResult.OK) folder.Text=dialog.SelectedPath; }
        }),2,2);
        toolsRow=new FlowLayoutPanel { Padding=new Padding(0,17,0,0), Dock=DockStyle.Fill, WrapContents=false };
        layout.Controls.Add(toolsRow,2,0);
        var openSource=ActionButton("Open file",delegate { PickSource(); });
        var options=ActionButton("Options",delegate { EditOptions(); });
        toolsRow.Controls.Add(openSource); toolsRow.Controls.Add(options);
        Shown+=delegate { if(edgeTransfer) toolsRow.Visible=false; };
        hints.SetToolTip(ipv4Only,"Use only IPv4 for this transfer. Try this when IPv6 connections time out.");
        hints.SetToolTip(url,"Paste a URL or magnet link, or choose a torrent, Metalink or URL list.");
        var bar=new FlowLayoutPanel {Padding=new Padding(0,12,0,0),Dock=DockStyle.Fill,WrapContents=false};
        layout.Controls.Add(bar,0,3); layout.SetColumnSpan(bar,3);
        var queueLabel=Caption("Queue"); queueLabel.Font=new Font("Segoe UI Semibold",12);
        queueLabel.Margin=new Padding(3,4,16,0); bar.Controls.Add(queueLabel);
        StyleButton(stop); StyleButton(retry); stop.Height=retry.Height=29;
        ipv4Only.Margin=new Padding(12,6,12,0);
        stop.AutoSize=retry.AutoSize=true; LabelButton(stop,"Pause"); LabelButton(retry,"Resume"); bar.Controls.Add(stop); bar.Controls.Add(retry); bar.Controls.Add(ipv4Only);
        stop.Click+=delegate { var row=Selected(); if(row==active && worker!=null) { PauseWorker(); } else if(row!=null && State(row)=="Queued") SetState(row,"Paused"); RefreshButtons(); };
        retry.Click+=delegate { var row=Selected(); if(row!=null) { SetState(row,"Queued"); row.ToolTipText=row.SubItems[0].Text; StartNext(); } };
        bar.Controls.Add(ActionButton("Open folder",delegate {
            var row=Selected(); string path=row==null?folder.Text:(string)row.Tag;
            try { Process.Start(new ProcessStartInfo(Path.GetFullPath(path)) {UseShellExecute=true}); }
            catch(Exception ex) { status.Text=ex.Message; }
        }));
        ConfigureTorrentMenu();
        queue.View=View.Details; queue.FullRowSelect=true; queue.HideSelection=false; queue.MultiSelect=false;
        queue.BorderStyle=BorderStyle.None;
        queue.SmallImageList=new ImageList { ImageSize=new Size(1,32) };
        queue.ShowItemToolTips=true; queue.Dock=DockStyle.Fill;
        queue.Columns.Add("Source",350); queue.Columns.Add("Status",105); queue.Columns.Add("Transfer",300); queue.Columns.Add("Progress",135);
        queue.OwnerDraw=true;
        queue.DrawColumnHeader+=delegate(object sender,DrawListViewColumnHeaderEventArgs e) { e.DrawDefault=true; };
        queue.DrawItem+=delegate(object sender,DrawListViewItemEventArgs e) { if(queue.View!=View.Details) e.DrawDefault=true; };
        queue.DrawSubItem+=DrawProgress;
        queue.Resize+=delegate {
            int statusWidth=queue.LogicalToDeviceUnits(105);
            int width=queue.ClientSize.Width-queue.LogicalToDeviceUnits(24);
            if(width<queue.LogicalToDeviceUnits(300)) return;
            queue.Columns[0].Width=width*32/100; queue.Columns[1].Width=statusWidth;
            queue.Columns[3].Width=width/5;
            queue.Columns[2].Width=width-queue.Columns[0].Width-statusWidth-queue.Columns[3].Width;
        };
        queue.SelectedIndexChanged+=delegate { RefreshButtons(); var row=Selected(); if(row!=null) status.Text=row.ToolTipText; };
        layout.Controls.Add(queue,0,4); layout.SetColumnSpan(queue,3);
        status.Dock=DockStyle.Fill; status.ForeColor=Color.FromArgb(66,80,105); status.AutoEllipsis=true; status.TextAlign=ContentAlignment.MiddleLeft;
        status.Text="Paste a file URL to start downloading."; layout.Controls.Add(status,0,5); layout.SetColumnSpan(status,3);
        Shown+=delegate { RestoreJobs(); };
        FormClosed+=delegate { foreach(var lease in leases.Values) lease.Dispose(); };
        FormClosing+=delegate(object sender,FormClosingEventArgs e) {
            if(!edgeTransfer && worker!=null && MessageBox.Show(this,"Pause the current download and save the queue before closing?","Close download manager",MessageBoxButtons.YesNo)!=DialogResult.Yes) { e.Cancel=true; return; }
            closing=true;
            if(worker!=null) { PauseWorker(); try { if(!worker.WaitForExit(8000)) KillWorker(); } catch(InvalidOperationException) {} }
        };
        RefreshButtons();
        ResumeLayout(true);
    }
    ListViewItem Selected() { return queue.SelectedItems.Count==0?null:queue.SelectedItems[0]; }
    string State(ListViewItem row) { return row.SubItems[1].Text; }
    void SetState(ListViewItem row,string value) { row.SubItems[1].Text=value;
        if(value=="Complete" || value=="Seeding") row.SubItems[3].Text="100%";
        else if(value=="Queued") row.SubItems[3].Text="0%";
        else if(value=="Metadata" || value=="Downloading") row.SubItems[3].Text="—";
        row.UseItemStyleForSubItems=false;
        row.SubItems[1].ForeColor=value=="Failed"?Color.Firebrick:value=="Complete"?Color.SeaGreen:value=="Downloading"?Color.FromArgb(51,78,174):SystemColors.GrayText; }
    void RefreshButtons() {
        var row=Selected(); string state=row==null?"":State(row);
        stop.Enabled=state=="Downloading" || state=="Seeding" || state=="Metadata" || state=="Queued";
        retry.Enabled=state=="Paused" || state=="Stopped" || state=="Failed";
    }
    void KillWorker() { if(worker!=null) try { worker.Kill(); } catch(InvalidOperationException) {} }
    void AddDownload() {
        string source=url.Text.Trim();
        Uri uri;
        if(!edgeTransfer && File.Exists(source) && Regex.IsMatch(source,@"\.(torrent|meta4|metalink|txt|list)$",RegexOptions.IgnoreCase)) source=Path.GetFullPath(source);
        else if(Uri.TryCreate(source,UriKind.Absolute,out uri) && (uri.Scheme=="http" || uri.Scheme=="https" || uri.Scheme=="ftp" || (!edgeTransfer && uri.Scheme=="magnet"))) source=uri.AbsoluteUri;
        else {
            status.Text="Enter a download URL, magnet link or existing torrent, Metalink or list file."; url.Focus(); return;
        }
        string path;
        try { path=Directory.CreateDirectory(folder.Text.Trim()).FullName; }
        catch(Exception ex) { status.Text=ex.Message; return; }
        var row=new ListViewItem(new string[]{source,"Queued","","0%"});
        row.Tag=path; row.ToolTipText=source; configurations[row]=Configuration(); queue.Items.Add(row); SaveJob(row); row.Selected=true;
        if(edgeTransfer) ((Button)AcceptButton).Enabled=false;
        url.Clear(); url.Focus(); StartNext();
    }
    static string Quote(string value) { return "\"" + Regex.Replace(value,@"(\\+)$","$1$1") + "\""; }
    void StartNext() {
        if(worker!=null || preparing || closing) return;
        foreach(ListViewItem row in queue.Items) {
            if(State(row)!="Queued") continue;
            TorrentJob torrent;
            torrents.TryGetValue(row,out torrent);
            if(torrent==null && TorrentSource(row.Text)) { PrepareTorrent(row); return; }
            SaveJob(row);
            active=row; stopping=false; SetState(row,"Downloading"); row.SubItems[2].Text="";
            Log("Starting transfer from "+(File.Exists(row.Text)?Path.GetFileName(row.Text):new Uri(row.Text).Scheme=="magnet"?"magnet link":new Uri(row.Text).Host)+" to "+row.Tag);
            Log(ipv4Only.Checked?"Network mode: IPv4 only":"Network mode: automatic");
            string savedPath=null;
            var paths=new System.Collections.Generic.List<string>();
            string configPath=Path.Combine(Path.GetTempPath(),"aria2-"+Guid.NewGuid().ToString("N")+".conf");
            var proc=new Process();
            proc.StartInfo=new ProcessStartInfo(engine,"--auto-save-interval=1 "+(ipv4Only.Checked?"--disable-ipv6=true ":"")+(browserAgent==null?"":"--user-agent="+Quote(browserAgent)+" ")+(referer==null?"":"--referer="+Quote(referer)+" ")+"--conf-path="+Quote(configPath)+" --seed-time="+(torrent==null?0:torrent.SeedMinutes)+(torrent==null?"":" --seed-ratio="+(torrent.Ratio??1M).ToString(System.Globalization.CultureInfo.InvariantCulture)+" --select-file="+torrent.Indices)+" --console-log-level=info --enable-color=false --show-console-readout=true --summary-interval=0 --auto-file-renaming=true --follow-torrent=false --follow-metalink=false --download-result=full --dir="+Quote((string)row.Tag)+(IsList(row.Text)?" --input-file=":" -- ")+Quote(torrent==null?row.Text:torrent.Metadata)) {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            DataReceivedEventHandler output=delegate(object sender,DataReceivedEventArgs e) {
                string line=e.Data;
                if(string.IsNullOrWhiteSpace(line) || closing) return;
                Post(delegate {
                    if(worker!=proc) return;
                    if(!Regex.IsMatch(line,@"(?i)(authorization|cookie|password|passwd)\s*[:=]")) Log(Regex.Replace(line,@"(?i)(GET |https?://)([^\s?]+)\?\S+", "$1$2?[redacted]"));
                    var controlFile=Regex.Match(line,@"Saving the segment file (.+)\.aria2$");
                    if(controlFile.Success && torrent==null && !IsList(row.Text)) {
                        string partialPath=controlFile.Groups[1].Value.Trim();
                        string existing;
                        if(!partialOutputs.TryGetValue(row,out existing) || existing!=partialPath) { partialOutputs[row]=partialPath; SaveJob(row); }
                    }
                    var receipt=Regex.Match(line,@"^\s*[0-9a-fA-F]+\|OK\s*\|[^|]*\|\s*100\|(.+)$");
                    if(receipt.Success) {
                        savedPath=receipt.Groups[1].Value.Trim(); paths.Add(savedPath);
                    } else if(paths.Count>0 && line.TrimStart().StartsWith("|")) {
                        string extra=line.Substring(line.LastIndexOf('|')+1).Trim();
                        if(Path.IsPathRooted(extra)) paths.Add(extra);
                    }
                    var match=Regex.Match(line,@"\[#\w+\s+([^\]]+)");
                    if(match.Success) {
                        row.SubItems[2].Text=match.Groups[1].Value;
                        UpdatePercent(row,match.Groups[1].Value);
                        if(torrent!=null) { torrent.Stats=TorrentStats(match.Groups[1].Value); row.SubItems[2].Text=torrent.Stats; row.ToolTipText=torrent.Stats; }
                        if(torrent!=null && match.Value.Contains("SEED(")) { SetState(row,"Seeding"); RefreshButtons(); }
                    }
                    if(line.IndexOf("errorCode=",StringComparison.OrdinalIgnoreCase)>=0) row.ToolTipText=line.Trim();
                });
            };
            proc.OutputDataReceived+=output; proc.ErrorDataReceived+=output;
            try {
                string config=configurations[row], partialPath;
                if(torrent==null && partialOutputs.TryGetValue(row,out partialPath) && File.Exists(partialPath+".aria2") &&
                    string.Equals(Path.GetDirectoryName(Path.GetFullPath(partialPath)),(string)row.Tag,StringComparison.OrdinalIgnoreCase))
                    config+="out="+Path.GetFileName(partialPath)+Environment.NewLine;
                File.WriteAllText(configPath,config,new System.Text.UTF8Encoding(false));
                proc.StartInfo.Arguments=CheckpointArguments()+proc.StartInfo.Arguments;
                worker=proc; proc.Start(); proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate {
                    proc.WaitForExit(); int code=proc.ExitCode; ReleaseSentinel(); RemoveConfig(configPath);
                    Post(delegate {
                        worker=null; active=null; proc.Dispose();
                        if(torrent!=null) {
                            paths.Clear(); foreach(string relative in torrent.Files) paths.Add(Path.Combine((string)row.Tag,relative));
                            savedPath=paths[0];
                        }
                        bool finishedSeed=stopping && State(row)=="Seeding";
                        string result=stopping && !finishedSeed?"Paused":(code==0 || finishedSeed) && File.Exists(savedPath)?"Complete":"Failed";
                        if(result=="Complete") {
                            string issue=null;
                            foreach(string downloaded in paths) {
                                issue=ValidateOutput(downloaded,expectedBytes);
                                if(issue!=null) break;
                            }
                            if(issue!=null) {
                                result="Failed"; row.ToolTipText=issue+" File: "+savedPath;
                            }
                        }
                        Log(result+"  "+(result=="Failed"?row.ToolTipText:savedPath));
                        SetState(row,result);
                        if(result=="Failed" && row.ToolTipText==row.Text) row.ToolTipText=code==0?"aria2 exited without a verified output file.":"aria2 exit code "+code;
                        if(result=="Complete") { ForgetJob(row); row.SubItems[2].Text=savedPath; row.ToolTipText=savedPath; }
                        status.Text=result=="Failed"?row.ToolTipText:result+"  "+(savedPath ?? row.Text);
                        if(edgeTransfer && result=="Complete") { edgeResult="manager"; LabelButton(edgeButton,"Done"); Log("Verified. Click Done to finish the Edge handoff."); }
                        if(edgeTransfer && result=="Failed") status.Text+="  Choose Continue in Edge or retry.";
                        FinishRemoval(row); StartNext(); RefreshButtons();
                    });
                });
            } catch(Exception ex) {
                ReleaseSentinel(); RemoveConfig(configPath); worker=null; active=null; proc.Dispose(); SetState(row,"Failed"); row.ToolTipText=status.Text=ex.Message; continue;
            }
            break;
        }
        RefreshButtons();
    }
    static void RemoveConfig(string path) {
        try { File.Delete(path); } catch(IOException) {} catch(UnauthorizedAccessException) {}
    }
    void Post(MethodInvoker callback) {
        if(closing) return;
        try { BeginInvoke(callback); } catch(InvalidOperationException) {}
    }
}



















