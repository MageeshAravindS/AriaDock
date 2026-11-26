using System;
using System.IO;
using System.Net;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows.Forms;

partial class DownloadManager {
    readonly Dictionary<ListViewItem,bool> pendingRemoval=new Dictionary<ListViewItem,bool>();
    static string SafeTorrentPath(string directory,string relative) {
        if(string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative)) return null;
        var parts=relative.Split('/','\\');
        if(parts.Any(p=>p.Length==0 || p=="." || p==".." || p.TrimEnd(' ','.')!=p || p.IndexOfAny(Path.GetInvalidFileNameChars())>=0)) return null;
        string root=Path.GetFullPath(directory).TrimEnd('\\')+"\\";
        string file=Path.GetFullPath(Path.Combine(root,relative));
        if(!file.StartsWith(root,StringComparison.OrdinalIgnoreCase)) return null;
        for(string p=file;p!=null;p=Path.GetDirectoryName(p)) {
            if((File.Exists(p)||Directory.Exists(p)) && (File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) return null;
        }
        return file;
    }
    static string Stat(string line,string field,string fallback) {
        var m=Regex.Match(line,@"(?:^|\s)"+field+@":([^\s(]+)");
        return m.Success?m.Groups[1].Value:fallback;
    }
    static string TorrentStats(string line) {
        return "↓ "+Stat(line,"DL","0B")+"/s   ↑ "+Stat(line,"UL","0B")+"/s   Connections "+Stat(line,"CN","0")+"   Seeders "+Stat(line,"SD","—")+"   ETA "+Stat(line,"ETA","—");
    }
    void ConfigureTorrentMenu() {
        var menu=new ContextMenuStrip();
        var playback=menu.Items.Add("Pause / Resume",null,delegate { if(stop.Enabled) stop.PerformClick(); else if(retry.Enabled) retry.PerformClick(); });
        var details=menu.Items.Add("Torrent details…",null,delegate { ShowTorrentDetails(Selected()); });
        var remove=menu.Items.Add("Remove torrent…",null,delegate { RequestRemoval(Selected()); });
        menu.Opening+=delegate(object sender,System.ComponentModel.CancelEventArgs e) {
            playback.Image=RoundedButton.IconAt("play-pause",queue.LogicalToDeviceUnits(16));
            menu.ImageScalingSize=playback.Image.Size; playback.Enabled=stop.Enabled || retry.Enabled;
            var row=Selected(); e.Cancel=row==null || !TorrentSource(row.Text);
            details.Enabled=row!=null && torrents.ContainsKey(row); remove.Enabled=!edgeTransfer;
        };
        queue.ContextMenuStrip=menu;
        queue.MouseDown+=delegate(object sender,MouseEventArgs e) {
            if(e.Button==MouseButtons.Right) { var hit=queue.GetItemAt(e.X,e.Y); if(hit==null) queue.SelectedItems.Clear(); else hit.Selected=true; }
        };
        queue.DoubleClick+=delegate { ShowTorrentDetails(Selected()); };
        queue.KeyDown+=delegate(object sender,KeyEventArgs e) { if(e.KeyCode==Keys.Delete && !edgeTransfer) RequestRemoval(Selected()); };
    }
    void RequestRemoval(ListViewItem row) {
        if(row==null || !TorrentSource(row.Text)) return;
        TorrentJob job; torrents.TryGetValue(row,out job);
        using(var f=new Form { Icon=AppIcon,Text="Remove torrent",AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,ClientSize=new Size(540,150),Font=Font,StartPosition=FormStartPosition.CenterParent}) {
            var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(12),FlowDirection=FlowDirection.TopDown,WrapContents=false};
            panel.Controls.Add(new Label { Text="Remove this torrent from the queue?",AutoSize=true });
            var files=new CheckBox { Text="Also permanently delete this job’s downloaded files and resume data",AutoSize=true,Enabled=job!=null && job.Owned!=null };
            panel.Controls.Add(files);
            var buttons=new FlowLayoutPanel { AutoSize=true };
            buttons.Controls.Add(ActionButton("Cancel",delegate { f.Close(); }));
            buttons.Controls.Add(ActionButton("Remove",delegate { f.DialogResult=DialogResult.OK; }));
            panel.Controls.Add(buttons); f.Controls.Add(panel);
            if(f.ShowDialog(this)!=DialogResult.OK) return;
            pendingRemoval[row]=files.Checked;
        }
        if(active==row) PauseWorker(); else FinishRemoval(row);
    }
    void FinishRemoval(ListViewItem row) {
        bool delete;
        if(!pendingRemoval.TryGetValue(row,out delete)) return;
        pendingRemoval.Remove(row);
        try {
            TorrentJob job;
            if(delete && torrents.TryGetValue(row,out job) && job.Owned!=null) foreach(string relative in job.Owned) {
                if(!job.Files.Contains(relative,StringComparer.OrdinalIgnoreCase) && relative!=job.Files[0].Split('/')[0]+".aria2") continue;
                string path=SafeTorrentPath((string)row.Tag,relative);
                if(path==null || !File.Exists(path)) continue;
                if(torrents.Any(other=>other.Key!=row && other.Value.Files.Any(name=>string.Equals(SafeTorrentPath((string)other.Key.Tag,name),path,StringComparison.OrdinalIgnoreCase)))) continue;
                File.Delete(path);
            }
            ForgetJob(row); torrents.Remove(row); configurations.Remove(row); partialOutputs.Remove(row); row.Remove(); RefreshButtons();
        } catch(Exception ex) { Log("Removal incomplete: "+ex.Message); status.Text=ex.Message; }
    }

    static int NetworkInt(BinaryReader r) { return IPAddress.NetworkToHostOrder(r.ReadInt32()); }
    static int[] PieceProgress(string path,TorrentJob job) {
        if(job.Starts==null || job.Lengths==null || !File.Exists(path)) return null;
        using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var r=new BinaryReader(stream)) {
            if(r.ReadByte()!=0 || r.ReadByte()!=1) return null;
            stream.Position=6; if(NetworkInt(r)!=20) return null;
            stream.Position+=20; int piece=NetworkInt(r);
            stream.Position+=16; int count=NetworkInt(r);
            if(piece<=0 || count<0 || count>stream.Length-stream.Position || count>16777216) return null;
            byte[] bits=r.ReadBytes(count);
            int[] result=new int[job.Files.Length];
            for(int i=0;i<result.Length;i++) {
                long start=job.Starts[i], end=start+job.Lengths[i], done=0;
                for(long k=start/piece;k*piece<end && k/8<bits.Length;k++) {
                    if((bits[k/8]&(128>>(int)(k%8)))!=0) done+=Math.Min(end,(k+1)*piece)-Math.Max(start,k*piece);
                }
                result[i]=end==start?100:(int)(100.0*done/(end-start));
            }
            return result;
        }
    }
    void ShowTorrentDetails(ListViewItem row) {
        TorrentJob job;
        if(row==null || !torrents.TryGetValue(row,out job)) return;
        using(var f=new Form { Icon=AppIcon, Text="Torrent details",Font=Font,AutoScaleDimensions=new SizeF(96,96),AutoScaleMode=AutoScaleMode.Dpi,Size=new Size(780,420),StartPosition=FormStartPosition.CenterParent })
        using(var timer=new Timer { Interval=1500 }) {
            var summary=new Label { Dock=DockStyle.Top,Height=56,Padding=new Padding(8) };
            var list=new ListView { Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true };
            list.Columns.Add("Selected file",570); list.Columns.Add("Progress",95);
            foreach(string name in job.Files) list.Items.Add(new ListViewItem(new[]{name,"—"}));
            Action refresh=delegate {
                summary.Text=State(row)+"    "+job.Stats+Environment.NewLine+"Seeding target: "+(job.Ratio??1M)+" ratio  /  "+job.SeedMinutes+" min";
                bool complete=State(row)=="Complete" || State(row)=="Seeding";
                int[] progress=null;
                if(!complete) try { progress=PieceProgress(Path.Combine((string)row.Tag,job.Files[0].Split('/')[0]+".aria2"),job); } catch(IOException) {} catch(UnauthorizedAccessException) {}
                for(int i=0;i<list.Items.Count;i++) list.Items[i].SubItems[1].Text=complete?"100%":progress==null?"—":progress[i]+"%";
            };
            timer.Tick+=delegate { refresh(); }; f.Controls.Add(list); f.Controls.Add(summary); refresh(); timer.Start(); f.ShowDialog(this);
        }
    }
}

