using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.News;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    private sealed record NoteLine(string Text, int Level, string Marker="", int Indent=0);
    private readonly ScrollViewer _ledger = new();
    private readonly List<(Control Header, TranslateTransform Pin)> _releaseHeaders = new();
    private ReleaseNews? _indexedNews;
    private readonly Dictionary<string,string> _originalNotes = new();
    private static readonly Regex ListMarker = new(@"^\s*(?:[-*+•◆▪–]|\d{1,3}[.)])\s+");
    private static readonly Regex Emphasis = new(@"`([^`]+)`|\*\*([\s\S]+?)\*\*|^([^:]{2,38})(?=:\s)|\b(?:\d+(?:\.\d+){1,4}|(?i:launcher|certificate|database|quest|raid|login|server|world\s+buffs?|боты|сервер))\b");

    private Control CreateNotesPage()
    {
        var page = new DockPanel();
        _notesQuery.Margin = new Thickness(0,0,0,6);
        DockPanel.SetDock(_notesQuery,Dock.Top);
        page.Children.Add(_notesQuery);
        _ledger.Background=Brush.Parse("#171719");
        _ledger.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        _ledger.ScrollChanged+=(_,_)=>PinVisibleRelease();
        page.Children.Add(_ledger);
        _notesQuery.TextChanged+=(_,_)=>RefreshNotes();
        return page;
    }

    private void PinVisibleRelease()
    {
        if (_ledger.Content is not StackPanel document) return;
        double top=_ledger.Offset.Y-document.Margin.Top;
        for (int i=0;i<_releaseHeaders.Count;i++)
        {
            var (header,pin)=_releaseHeaders[i];
            var bounds=header.Bounds;
            // The next release pushes its predecessor out of the viewport.
            // Transform the real heading so scrolling preserves its single reading-order entry.
            double end=i+1<_releaseHeaders.Count ? _releaseHeaders[i+1].Header.Bounds.Y : document.Bounds.Height;
            double distance=Math.Max(0,Math.Min(top,end-bounds.Height)-bounds.Y);
            if (pin.Y!=distance) pin.Y=distance;
        }
    }

    private static Control RenderNote(NoteLine line)
    {
        var text = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontFamily = SkinFonts.Reading,
            FontSize = FeedLayout.BodySize,
            LineHeight = FeedLayout.LineHeight,
            Foreground = Brush.Parse("#E4DCD2")
        };
        if (line.Level < 2)
        {
            bool release = line.Level == 0;
            AutomationProperties.SetHeadingLevel(text, line.Level + 1);
            text.FontSize = release ? 12 : 11;
            text.LineHeight = release ? 16 : 15;
            text.FontWeight = FontWeight.Bold;
            text.Foreground = Brush.Parse(release ? "#F4CD8D" : "#DBA76D");
            text.Text = line.Text;
            return new Border
            {
                Child = text,
                Margin = new Thickness(0, release ? 8 : 7, 0, 3),
                Padding = release ? new Thickness(9, 5) : new Thickness(0, 0, 0, 2),
                Background = release ? Brush.Parse("#312C28") : null,
                BorderThickness = release ? new Thickness(2,0,0,0) : new Thickness(0,0,0,1),
                BorderBrush = Brush.Parse("#745C46")
            };
        }
        if (line.Level == 4)
        {
            text.FontFamily = SkinFonts.Mono;
            text.Text = line.Text;
            return text;
        }
        string body = FeedLayout.Wrap(line.Text);
        int last = 0;
        foreach (Match m in Emphasis.Matches(body))
        {
            text.Inlines!.Add(new Run(body.Substring(last, m.Index-last)));
            string term = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Value;
            text.Inlines.Add(new Run(term) { Foreground = Brush.Parse("#EFBE83"), FontWeight = FontWeight.SemiBold });
            last = m.Index + m.Length;
        }
        text.Inlines!.Add(new Run(body.Substring(last)));
        if (line.Level != 2)
        {
            text.Margin = new Thickness(0, 1, 6, 4);
            return text;
        }
        var row=new Grid {ColumnDefinitions=new ColumnDefinitions("Auto,*"),
            Margin=new Thickness(5+line.Indent,1,6,3)};
        row.Children.Add(new TextBlock {Text=line.Marker,FontSize=FeedLayout.BodySize,LineHeight=FeedLayout.LineHeight,
            MinWidth=18,Margin=new Thickness(0,0,3,0),Foreground=Brush.Parse("#C89056")});
        Grid.SetColumn(text,1); row.Children.Add(text);
        return row;
    }

    private static IEnumerable<NoteLine> Sections(string body,string title)
    {
        var rows=new List<NoteLine>();
        bool continuation=false, code=false, paragraph=false;
        string[] lines=body.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
        for(int i=0;i<lines.Length;i++) {
            var raw=lines[i];
            var line=raw.Trim();
            if(line.StartsWith("```")) {code=!code; continuation=paragraph=false; continue;}
            if(code) {rows.Add(new(raw,4));continue;}
            if(line.Length==0) {paragraph=continuation=false;continue;}
            var label=line.TrimStart('#').Trim().Trim('*').Trim();
            if(rows.Count==0 && label.Equals(title,StringComparison.OrdinalIgnoreCase)) continue;
            var mark=ListMarker.Match(line);
            if(mark.Success) {
                string marker=mark.Value.Trim();
                rows.Add(new(line.Substring(mark.Length),2,char.IsDigit(marker[0])?marker:"•",
                    Math.Min(2,(raw.Length-raw.TrimStart().Length)/2)*12));
                continuation=true; paragraph=false;continue;
            }
            bool beforeList=i+1<lines.Length && ListMarker.IsMatch(lines[i+1]);
            bool markdownHeading = Regex.IsMatch(line, @"^#{1,6}\s+");
            bool boldLine = line.Length > 4 && line.StartsWith("**") && line.IndexOf("**", 2, StringComparison.Ordinal) == line.Length - 2;
            bool shortLabel = label.Length <= 64 && !Regex.IsMatch(label, @"[.!?。！？](?:\s|$)");
            if (shortLabel && (markdownHeading || boldLine || line.EndsWith(":") ||
                beforeList && label.Length > 0 && label.Length < 48 && !char.IsPunctuation(label[^1])))
            {
                rows.Add(new(label.TrimEnd(':'),1)); paragraph=continuation=false; continue;
            }
            // Feed authors also use a heading or bold markup for introductory paragraphs.
            if (markdownHeading || boldLine) line = label;
            if((continuation || paragraph) && rows.Count>0) {
                var previous=rows[^1];
                rows[^1]=previous with {Text=previous.Text+" "+line};
            } else {rows.Add(new(line,3));paragraph=true;}
        }
        return rows;
    }

    private void RefreshNotes()
    {
        
        _notesQuery.PlaceholderText=RaidStrings.T("search");
        if(!ReferenceEquals(_indexedNews,_news)) {
            _indexedNews=_news;
            _originalNotes.Clear();
            try {
                using var file=File.OpenRead(Path.Combine(_configDir,ReleaseFeedClient.CacheFileName));
                using var json=JsonDocument.Parse(file);
                if(json.RootElement.ValueKind==JsonValueKind.Array)
                    foreach(var release in json.RootElement.EnumerateArray().Take(ReleaseFeed.MaxReleases))
                        if(release.ValueKind==JsonValueKind.Object && release.TryGetProperty("body",out var element) && element.ValueKind==JsonValueKind.String) {
                            var body=element.GetString()!;
                            _originalNotes[ReleaseFeed.CleanMarkdown(body)]=body;
                        }
            } catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException) {}
        }
        var query=(_notesQuery.Text??"").Trim();
        var rows=new List<NoteLine>();
        foreach(var entry in _news?.Entries??Array.Empty<ReleaseEntry>()) {
            if(!(entry.Title+" "+entry.Date+" "+entry.Notes).Contains(query,StringComparison.OrdinalIgnoreCase)) continue;
            rows.Add(new(entry.Title+"     "+entry.Date,0));
            rows.AddRange(Sections(_originalNotes.GetValueOrDefault(entry.Notes,entry.Notes),entry.Title));
        }
        if(rows.Count==0) rows.Add(new(query.Length==0?L.T("news.empty"):RaidStrings.T("empty"),3));
        var document=new StackPanel { Margin=new Thickness(10,6) };
        _releaseHeaders.Clear();
        foreach(var row in rows)
        {
            var control=RenderNote(row);
            if(row.Level==0)
            {
                var pin=new TranslateTransform();
                control.RenderTransform=pin;
                control.ZIndex=1;
                _releaseHeaders.Add((control,pin));
            }
            document.Children.Add(control);
        }
        document.SizeChanged+=(_,_)=>PinVisibleRelease();
        _ledger.Content=document;
        _ledger.Offset=default;
    }
}
