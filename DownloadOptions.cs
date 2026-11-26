using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

partial class DownloadManager {
    readonly ToolTip hints = new ToolTip { AutoPopDelay=15000, InitialDelay=400, ReshowDelay=100 };
    readonly Dictionary<string,string> settings = new Dictionary<string,string>();
    readonly Dictionary<ListViewItem,string> configurations = new Dictionary<ListViewItem,string>();
    static bool IsList(string p) { return File.Exists(p) && (p.EndsWith(".txt",StringComparison.OrdinalIgnoreCase) || p.EndsWith(".list",StringComparison.OrdinalIgnoreCase)); }
    void PickSource() {
        using(var picker=new OpenFileDialog { Filter="Torrent, Metalink or URL list|*.torrent;*.meta4;*.metalink;*.txt;*.list" }) {
            if(picker.ShowDialog(this)==DialogResult.OK) url.Text=picker.FileName;
        }
    }
    void ShowReference(string args) {
        using(var p=new Process { StartInfo=new ProcessStartInfo(engine,args) { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true } }) {
            p.Start(); string output=p.StandardOutput.ReadToEnd(); p.WaitForExit();
            using(var dialog=new Form { Icon=AppIcon, AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi, Text="aria2 reference", Size=new Size(800,560), StartPosition=FormStartPosition.CenterParent }) {
                dialog.Controls.Add(new TextBox { Multiline=true, ReadOnly=true, ScrollBars=ScrollBars.Both, WordWrap=false, Dock=DockStyle.Fill, Text=output.Replace("\r\n","\n").Replace("\n",Environment.NewLine), Font=new Font("Consolas",10) });
                dialog.ShowDialog(this);
            }
        }
    }
    // Group, option key, display label, initial value and available presets.
    static readonly string[] fields = {
        "Downloads|out|Output filename (optional)",
        "Downloads|split|Connections per file|5|1 2 4 5 8 16",
        "Downloads|max-connection-per-server|Connections per server|1|1 2 4 8 16",
        "Downloads|min-split-size|Minimum split size|20M|1M 5M 10M 20M 64M",
        "Downloads|max-concurrent-downloads|Parallel jobs in a URL list|5|1 2 3 5 8",
        "Downloads|file-allocation|Disk allocation method|none|none prealloc trunc falloc",
        "Downloads|continue|Resume partial files|false|false true",
        "Downloads|check-integrity|Verify available hashes|false|false true",
        "Downloads|force-sequential|Fetch URL arguments in order|false|false true",
        "Downloads|log|Log file path (optional)",
        "Torrents|max-overall-upload-limit|Total upload limit (0 = unlimited)|0|0 128K 512K 1M 5M",
        "Torrents|max-upload-limit|Upload per torrent (0 = unlimited)|0|0 64K 256K 1M",
        "Torrents|listen-port|Incoming TCP ports|6881-6999|6881-6999 6881 51413",
        "Torrents|dht-listen-port|Peer discovery UDP ports|6881-6999|6881-6999 6881 51413",
        "Torrents|enable-dht|IPv4 peer discovery (DHT)|true|false true",
        "Torrents|enable-dht6|IPv6 peer discovery (DHT)|false|false true",
        "Torrents|dht-listen-addr6|IPv6 bind address (optional)",
        "Authentication|http-user|HTTP username",
        "Authentication|http-passwd|HTTP password",
        "Authentication|ftp-user|FTP username",
        "Authentication|ftp-passwd|FTP password",
        "Authentication|load-cookies|Cookie file path (optional)"
    };
    static string CheckSetting(string key,string value) {
        if(value.IndexOfAny(new char[]{'\r','\n','\0'})>=0) return "Enter a single line.";
        int n;
        if(key=="split" || key=="max-concurrent-downloads" || key=="max-connection-per-server") {
            if(!int.TryParse(value,out n) || n<1 || (key=="max-connection-per-server" && n>16))
                return key=="max-connection-per-server"?"Choose 1 to 16 connections.":"Enter a positive whole number.";
        }
        if(key=="listen-port" || key=="dht-listen-port") {
            foreach(string part in value.Split(',')) {
                string[] ends=part.Split('-'); int previous=1024;
                if(ends.Length>2) return "Enter ports or ranges, such as 6881-6999.";
                foreach(string end in ends) {
                    if(!int.TryParse(end,out n) || n<previous || n>65535) return "Use ascending port ranges between 1024 and 65535.";
                    previous=n;
                }
            }
        }
        if(key=="min-split-size" || key.EndsWith("upload-limit")) {
            var m=System.Text.RegularExpressions.Regex.Match(value,@"^(\d+)([KM]?)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            long amount;
            if(!m.Success || !long.TryParse(m.Groups[1].Value,out amount)) return "Enter bytes or use K or M, for example 512K.";
            long scale=m.Groups[2].Value.ToUpperInvariant()=="M"?1048576:m.Groups[2].Value.Length>0?1024:1;
            if(amount>long.MaxValue/scale) return "Value is too large.";
            if(key=="min-split-size" && (amount*scale<1048576 || amount*scale>1073741824)) return "Choose a size from 1M to 1024M.";
        }
        return null;
    }
    void EditOptions() {
        using(var dialog=new Form { Icon=AppIcon, AutoScaleDimensions=new SizeF(96,96), AutoScaleMode=AutoScaleMode.Dpi, Text="Download options", Size=new Size(740,570), MinimumSize=new Size(630,420), Font=Font, Padding=new Padding(12), StartPosition=FormStartPosition.CenterParent }) {
            var tabs=new TabControl { Dock=DockStyle.Fill };
            var inputs=new Dictionary<string,Control>();
            var pages=new Dictionary<string,TableLayoutPanel>();
            var defaults=new Dictionary<string,string>();
            foreach(string definition in fields) {
                string[] f=definition.Split('|');
                string key=f[1], initial=f.Length>3?f[3]:"", current;
                if(!settings.TryGetValue(key,out current) || current.Length==0) current=initial;
                TableLayoutPanel table;
                if(!pages.TryGetValue(f[0],out table)) {
                    var page=new TabPage(f[0]) { AutoScroll=true, BackColor=Color.White };
                    table=new TableLayoutPanel { Dock=DockStyle.Top, AutoSize=true, ColumnCount=2, Padding=new Padding(12) };
                    table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,52));
                    table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,48));
                    page.Controls.Add(table); tabs.TabPages.Add(page); pages.Add(f[0],table);
                }
                Control input;
                if(f.Length>4) {
                    bool fixedChoices=f[4]=="false true" || key=="file-allocation";
                    var combo=new ComboBox { DropDownStyle=fixedChoices?ComboBoxStyle.DropDownList:ComboBoxStyle.DropDown };
                    combo.Items.AddRange(f[4].Split(' ')); combo.Text=current;
                    input=combo;
                } else input=new TextBox { Text=current, UseSystemPasswordChar=key.EndsWith("-passwd") };
                input.Dock=DockStyle.Fill; input.Margin=new Padding(4,5,4,5);
                input.AccessibleName=f[2]; table.Controls.Add(Caption(f[2])); table.Controls.Add(input);
                inputs.Add(key,input); defaults.Add(key,initial);
            }
            var actions=new FlowLayoutPanel { Dock=DockStyle.Bottom, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, Padding=new Padding(0,8,0,0) };
            var save=ActionButton("Apply",delegate {
                var next=new Dictionary<string,string>();
                foreach(var pair in inputs) {
                    string value=pair.Value.Text;
                    string error=CheckSetting(pair.Key,value);
                    if(error!=null) {
                        tabs.SelectedTab=(TabPage)pair.Value.Parent.Parent; pair.Value.Focus();
                        MessageBox.Show(dialog,error,pair.Value.AccessibleName); return;
                    }
                    if(value!=defaults[pair.Key]) next.Add(pair.Key,value);
                }
                settings.Clear(); foreach(var pair in next) settings.Add(pair.Key,pair.Value);
                dialog.Close();
            });
            actions.Controls.Add(ActionButton("Reset defaults",delegate {
                foreach(var pair in inputs) pair.Value.Text=defaults[pair.Key];
            }));            save.BackColor=Color.FromArgb(51,78,174); save.ForeColor=Color.White;
            actions.Controls.Add(save);
            actions.Controls.Add(ActionButton("Option help",delegate { ShowReference("--no-conf -h#basic"); }));
            actions.Controls.Add(ActionButton("Version",delegate { ShowReference("--version"); }));
            actions.Controls.Add(ActionButton("List files...",delegate {
                using(var pick=new OpenFileDialog { Filter="Torrent or Metalink|*.torrent;*.meta4;*.metalink" })
                    if(pick.ShowDialog(dialog)==DialogResult.OK) ShowReference("--no-conf --show-files -- "+Quote(pick.FileName));
            }));
            var hint=new Label { Text="Choose a preset or type a custom number, size or port range.", Dock=DockStyle.Top, Height=32 };
            dialog.Controls.Add(tabs); dialog.Controls.Add(hint); dialog.Controls.Add(actions); dialog.ShowDialog(this);
        }
    }
    string Configuration() {
        var text=new StringBuilder();
        text.AppendLine("file-allocation=none"); text.AppendLine("continue=false");
        foreach(var pair in settings) if(pair.Value.Length>0) text.AppendLine(pair.Key+"="+pair.Value);
        return text.ToString();
    }
}



