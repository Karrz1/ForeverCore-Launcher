using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.App.Tabs;
using Avalonia.Interactivity;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    private readonly Canvas _raidHome = new() { Width = 1120, Height = 651 };
    private readonly TextBlock _heroStatus = new();
    private readonly Lamp _heroLamp = new();
    private readonly FButton _changeRealm = new(), _join = new(), _host = new();
    private readonly TextBlock _latest = new(), _toolsTitle = new();
    private const double TileWidth = 256;
    private const double CaptionInset = 11;
    private const double CaptionIconAndGap = 24;
    private readonly TextBlock[] _captions = new TextBlock[4];
    private readonly Button[] _tiles = new Button[4];
    private readonly RealmActionSlot _realmActionSlot = new() { Background = Brushes.Transparent };

    private sealed class RealmActionSlot : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);
    }

    private static void At(Control c,double x,double y)
    {
        Canvas.SetLeft(c,x);
        Canvas.SetTop(c,y);
    }


    private void SetRealmCardLayout(bool expanded)
    {
        RealmCard.Height=expanded ? 194 : 40;
        double discordTop=Canvas.GetTop(RealmCard)+RealmCard.Height+8;
        At(DiscordRow,810,discordTop);
        At(AiHit,810,discordTop+DiscordRow.Height+8);
    }

    private ElfIcon? _realmHeadingIcon;
    private void StyleRealmHeading()
    {
        bool universal=SkinPalette.Name=="slate";
        RealmCard.Motif=universal ? RaidMotif.Forge : null;
        if(_realmHeadingIcon!=null) _realmHeadingIcon.IsVisible=universal;
        At(StatusTitle,universal ? 850 : 822,60);
        RealmCard.InvalidateVisual();
    }

    private void BuildRaidHome()
    {
        var stage = (Canvas)NavHome.Parent!;
        stage.Children.Insert(0,_raidHome);
        void Add(Control c,double x,double y) { _raidHome.Children.Add(c); At(c,x,y); }
        // Give the menu its own space above the existing page canvas. Its children
        // keep their page-local coordinates when switching realms, tabs or languages.
        const double toolbarHeight=56;
        var layout=new Canvas {Width=DesignWidth,Height=DesignHeight};
        Content=layout;
        layout.Children.Add(stage);
        At(stage,0,20);
        var toolbar=new Canvas { Width=DesignWidth, Height=toolbarHeight };
        layout.Children.Add(toolbar);
        toolbar.Children.Add(new Border {
            Width=DesignWidth, Height=toolbarHeight, IsHitTestVisible=false,
            Background=SkinPalette.Brush(Color.Parse("#141518")),
            BorderBrush=SkinPalette.Brush(Color.Parse("#6A5241")), BorderThickness=new Thickness(0,0,0,1)
        });
        foreach(var dividerX in new[]{168d,920d})
        {
            var divider=new Border { Width=1, Height=21, Background=SkinPalette.Brush(Color.Parse("#564438")),IsHitTestVisible=false };
            toolbar.Children.Add(divider);
            At(divider,dividerX,(toolbarHeight-divider.Height)/2);
        }
        foreach(var tab in new FButton[] { NavHome,TabNews,TabNotes,TabServer,NavMulti,TabAi,TabSettings })
        {
            var left=Canvas.GetLeft(tab)+196;
            stage.Children.Remove(tab);
            toolbar.Children.Add(tab);
            At(tab,left,(toolbarHeight-tab.Height)/2);
        }
        PagePanel.IsHitTestVisible=false;
        ContentTitle.IsHitTestVisible=false;
        Add(new Border { Width=205, Height=132, IsHitTestVisible=false, CornerRadius=new CornerRadius(6),
            BorderThickness=new Thickness(1), BorderBrush=SkinPalette.Brush(Color.Parse("#605F686D")) },40,143);
        const double linkLeft=51, firstRow=147, rowPitch=31, rowHeight=30;
        const double iconCenter=11, labelLeft=25;
        _heroStatus.FontSize=13;
        _heroStatus.Foreground=Brushes.White;
        _heroStatus.Height=rowHeight;
        _heroStatus.VerticalAlignment=VerticalAlignment.Center;
        _heroStatus.Padding=new Thickness(0,6,0,0);
        Add(_heroLamp,linkLeft+iconCenter-_heroLamp.Offset,firstRow+rowHeight/2-_heroLamp.Offset);
        Add(_heroStatus,linkLeft+labelLeft,firstRow);
        void Link(FButton button,int row,string path)
        {
            button.LinkGlyph=Geometry.Parse(path);
            button.Kind=BtnKind.ElfTab;
            button.Width=183;
            button.Height=rowHeight;
            Add(button,linkLeft,firstRow+row*rowPitch);
        }
        // Realm switch, friend invitation, hosted computer. Shared 16-unit icon grid.
        Link(_changeRealm,1,"M2 5H14L11 2 M14 11H2L5 14");
        Link(_join,2,"M8 5A2.5 2.5 0 1 1 3 5A2.5 2.5 0 1 1 8 5 M1 14Q1 9 5.5 9Q8 9 9 10 M12 7V13 M9 10H15");
        Link(_host,3,"M2 2.5H14V11H2Z M8 11V14 M5 14H11");
        BuildMultiplayerCards();
        _join.Click += async (_,_) => { if(ServerTabContent is {} tab) await tab.JoinFromMenuAsync(); };
        _host.Click += async (_,_) => { if(ServerTabContent is {} tab) await tab.HostFromMenuAsync(); };
        _changeRealm.Click += (_,_) => {
            if(!_settings.RealmExpanded) { _settings.RealmExpanded=true; SaveSettings(); ApplyRealmExpanded(); }
            ServerBox.Focus(); ServerBox.IsDropDownOpen=true;
        };

        RealmCard.PlainServiceCard=DiscordRow.PlainServiceCard=AiHit.PlainServiceCard=true;
        At(RealmCard,810,50); RealmCard.Width=282;
        // Move the original status icon and the panel containing its live status lamp.
        foreach(var c in stage.Children) {
            if(c is ElfIcon icon && Canvas.GetLeft(c)==762) { _realmHeadingIcon=icon; At(icon,821,60); }
        }
        StyleRealmHeading(); At(RealmToggle,1050,58);
        At(ServerBox,822,94); ServerBox.Width=255;
        if(StatusText.Parent?.Parent is Panel indicator) {At(indicator,819,129); indicator.Width=146; ((StackPanel)StatusText.Parent).HorizontalAlignment=HorizontalAlignment.Left;}
        void PlaceEndpoint(OutlineText label,Lamp lamp,OutlineText latency,double left)
        {
            // Measure the localized label first. Its live lamp follows it in either language.
            stage.Children.Remove(label);
            stage.Children.Remove(lamp);
            stage.Children.Remove(latency);
            var heading=new StackPanel {Orientation=Orientation.Horizontal,Spacing=4};
            label.Height=18;
            label.CenterVertically=true;
            lamp.VerticalAlignment=VerticalAlignment.Center;
            heading.Children.Add(label);
            heading.Children.Add(lamp);
            var endpoint=new StackPanel {Width=116,Spacing=2};
            latency.Width=116;
            endpoint.Children.Add(heading);
            endpoint.Children.Add(latency);
            stage.Children.Add(endpoint);
            At(endpoint,left,157);
        }
        PlaceEndpoint(LoginLabel,LoginLamp,LoginMs,822);
        PlaceEndpoint(WorldLabel,WorldLamp,WorldMs,960);
        At(RealmRule,948,159); RealmRule.Width=1; RealmRule.Height=34;
        foreach(var heading in new[] { DiscordTitle,AiTitle,StatusTitle,ContentTitle,_latest })
        {
            heading.FontFamily=SkinFonts.Display;
            heading.FontWeight=FontWeight.Bold;
        }
        DiscordTitle.FontSize=AiTitle.FontSize=16;
        foreach(var label in new[] { AiText, DiscordSub })
        {
            label.FontFamily=new FontFamily("Segoe UI");
            label.Foreground=SkinPalette.Brush(Color.Parse("#C9BEB2"));
        }
        stage.Children.Remove(RealmStart);
        AutomationProperties.SetAutomationId(_realmActionSlot,"RaidRealmActionSlot");
        AutomationProperties.SetControlTypeOverride(_realmActionSlot,AutomationControlType.Group);
        AutomationProperties.SetAutomationId(RealmStart,"RaidRealmAction");
        _realmActionSlot.Child=RealmStart;
        _realmActionSlot.Width=RealmStart.Width=255;
        _realmActionSlot.Height=RealmStart.Height;
        stage.Children.Add(_realmActionSlot);
        At(_realmActionSlot,822,204);
        _realmActionSlot.GotFocus+=(_,_)=>{
            if(_realmActionSlot.IsFocused && !RealmStart.IsEnabled)
                ToolTip.SetIsOpen(_realmActionSlot,true);
        };
        _realmActionSlot.LostFocus+=(_,_)=>ToolTip.SetIsOpen(_realmActionSlot,false);
        DiscordRow.Width=AiHit.Width=282;
        SetRealmCardLayout(_settings.RealmExpanded);
        _latest.FontSize=22; _latest.FontWeight=FontWeight.Bold;
        _latest.Foreground=SkinPalette.Brush(Color.Parse("#EDCB94"));
        Add(_latest,32,468);
        _toolsTitle.FontFamily=SkinFonts.Display;
        _toolsTitle.FontSize=_latest.FontSize;
        _toolsTitle.FontWeight=_latest.FontWeight;
        _toolsTitle.Foreground=_latest.Foreground;
        var group=new Grid {Width=792, Height=30, ColumnDefinitions=new ColumnDefinitions("Auto,*")};
        group.Children.Add(_toolsTitle);
        var rule=new Border {Height=1, Margin=new Thickness(12,0,1,0), VerticalAlignment=VerticalAlignment.Center,
            Background=SkinPalette.Brush(Color.Parse("#796E5844")), IsHitTestVisible=false};
        Grid.SetColumn(rule,1);
        group.Children.Add(rule);
        Add(group,300,468);
        var cards=new Grid {Width=4*TileWidth+36, Height=144, ColumnDefinitions=new ColumnDefinitions("*,12,*,12,*,12,*")};
        Add(cards,32,507);
        var art=ArtSheet.Pic("feature-art");
        int[] starts={25,423,809,1196};
        int[] ends={403,788,1174,1562};
        // Chronicle, party, wrench and automaton, drawn on the same 20-unit grid.
        string[] captionSymbols={
            "M3 3H14Q17 3 17 6V16H6Q3 16 3 13Z M3 13Q3 11 6 11H17 M6 6H13 M6 8.5H11",
            "M8 8A3 3 0 1 0 8 2A3 3 0 1 0 8 8Z M1.5 16Q1.5 10 8 10Q14 10 14 16 M13 3Q18 3 17 7Q16 9 14 9 M15 11Q19 12 19 16",
            "M17 2L13 6L14 9L17 10L20 7Q20 15 13 14L6 20Q3 21 2 18L9 11Q7 4 13 2Z",
            "M3 7Q3 5 5 5H15Q17 5 17 7V15Q17 17 15 17H5Q3 17 3 15Z M10 5V1 M1 9V13 M19 9V13 M6 9V11 M14 9V11 M7 14H13"
        };
        Action[] actions={ ()=>SelectTab(TabId.Notes),ShowMultiplayer,()=>SelectTab(TabId.Server),()=>SelectTab(TabId.Ai) };
        for(int i=0;i<4;i++)
        {
            var grid=new Grid { RowDefinitions=new RowDefinitions("*,36") };
            var picture=new Image { Margin=new Thickness(-8),
                Source=art==null ? null : new CroppedBitmap(art,new PixelRect(starts[i],720,ends[i]-starts[i],159)),
                Stretch=Stretch.UniformToFill, ClipToBounds=true
            };
            grid.Children.Add(new Border { ClipToBounds=true, Child=picture });
            var label=new TextBlock { FontFamily=SkinFonts.Display,FontSize=18,FontWeight=FontWeight.Bold, Foreground=Brushes.White };
            var captionFill=SkinPalette.Brush(Color.Parse("#14161A"));
            var symbol=new Avalonia.Controls.Shapes.Path { Data=Geometry.Parse(captionSymbols[i]),
                Stroke=SkinPalette.Brush(Color.Parse("#D1B38B")), StrokeThickness=1.5,
                Width=16,Height=16,Stretch=Stretch.Uniform,VerticalAlignment=VerticalAlignment.Center };
            var captionRow=new Grid {ColumnDefinitions=new ColumnDefinitions("16,8,*"),VerticalAlignment=VerticalAlignment.Center};
            label.TextWrapping=TextWrapping.NoWrap;
            label.VerticalAlignment=VerticalAlignment.Center;
            Grid.SetColumn(label,2);
            captionRow.Children.Add(symbol);
            captionRow.Children.Add(label);
            var caption=new Border { Background=captionFill, Padding=new Thickness(CaptionInset,0), Child=captionRow };
            Grid.SetRow(caption,1);
            grid.Children.Add(caption);
            var shell=new Grid();
            var surface=new Border { CornerRadius=new CornerRadius(8), Background=captionFill, ClipToBounds=true, Child=grid };
            shell.Children.Add(surface);
            // A final overlay keeps the stroke above both the moving image and the opaque caption.
            var frame=new Border { CornerRadius=new CornerRadius(8), BorderThickness=new Thickness(1.5),
                BorderBrush=SkinPalette.Brush(Color.Parse("#8D7961")), IsHitTestVisible=false };
            shell.Children.Add(frame);
            var button=new Button { HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,
                Padding=new Thickness(0), BorderThickness=new Thickness(0),
                Template=new Avalonia.Controls.Templates.FuncControlTemplate<Button>((_,_)=>shell) };
            var drift=new TranslateTransform();
            
            picture.RenderTransform=drift;
            
            double tx=0,ty=0;
            bool moving=false;
            void Animate()
            {
                drift.X+=(tx-drift.X)*.23;
                drift.Y+=(ty-drift.Y)*.23;
                
                if(Math.Abs(tx-drift.X)+Math.Abs(ty-drift.Y)<.04) StopMotion();
            }
            void StopMotion()
            {
                if(!moving)return;
                moving=false; ElfClock.Tick-=Animate; ElfClock.Leave();
            }
            void Aim(double x,double y)
            {
                tx=x;ty=y;
                if(moving)return;
                moving=true;ElfClock.Tick+=Animate;ElfClock.Join();
            }
            button.PointerMoved+=(_,e)=>{var pos=e.GetPosition(button); Aim((pos.X/button.Bounds.Width-.5)*12,(pos.Y/button.Bounds.Height-.5)*9);};
            button.PointerExited+=(_,_)=>Aim(0,0);
            button.DetachedFromVisualTree+=(_,_)=>StopMotion();
            var action=actions[i]; button.Click+=(_,_)=>action();
            button.PointerEntered+=(_,_)=>frame.BorderBrush=SkinPalette.Brush(NightElfArt.Accent);
            button.PointerExited+=(_,_)=>frame.BorderBrush=SkinPalette.Brush(Color.Parse("#8D7961"));
            _captions[i]=label; _tiles[i]=button; Grid.SetColumn(button,i*2); cards.Children.Add(button);
        }
    }

    private void SetRealmActionAvailability(string? reason)
    {
        bool enabled=reason==null;
        _realmActionSlot.IsVisible=_settings.RealmExpanded;
        _realmActionSlot.Focusable=!enabled;
        RealmStart.IsEnabled=enabled;
        RealmStart.IsHitTestVisible=enabled;
        if(enabled || !_realmActionSlot.IsVisible)
            ToolTip.SetIsOpen(_realmActionSlot,false);
        if(!Equals(ToolTip.GetTip(_realmActionSlot),reason))
            ToolTip.SetTip(_realmActionSlot,reason);
        AutomationProperties.SetName(_realmActionSlot,enabled ? null : RealmStart.Text);
        AutomationProperties.SetName(RealmStart,RealmStart.Text);
        AutomationProperties.SetHelpText(_realmActionSlot,reason);
        AutomationProperties.SetHelpText(RealmStart,reason);
    }

    private readonly TextBlock _joinCardTitle=new(), _hostCardTitle=new();
    private double _fullPageHeight;

    private void BuildMultiplayerCards()
    {
        _fullPageHeight=PagePanel.Height;
        MultiPage.Children.Clear();
        var pair=new Grid { ColumnDefinitions=new ColumnDefinitions("*,12,*") };
        MultiPage.Children.Add(pair);
        void AddCard(int column,TextBlock title, TextBlock description,Button action,Geometry symbol,TextBlock? status)
        {
            var content=new StackPanel {Spacing=7};
            var header=new Grid {ColumnDefinitions=new ColumnDefinitions("17,9,*")};
            header.Children.Add(new Avalonia.Controls.Shapes.Path {Data=symbol,Stretch=Stretch.Uniform,
                Stroke=SkinPalette.Brush(Color.Parse("#DDAB79")),StrokeThickness=1.4, Width=17,Height=17,
                VerticalAlignment=VerticalAlignment.Center});
            title.FontFamily=SkinFonts.Display;
            title.FontWeight=FontWeight.Bold;
            title.FontSize=20;
            title.TextWrapping=TextWrapping.Wrap;
            Grid.SetColumn(title,2);
            header.Children.Add(title);
            content.Children.Add(header);
            description.FontFamily=SkinFonts.Reading;
            description.FontWeight=FontWeight.Normal;
            description.FontSize=13;
            description.LineHeight=18;
            description.Margin=default;
            content.Children.Add(description);
            if(status!=null)
            {
                status.Margin=new Thickness(0,2,0,0);
                status.FontFamily=description.FontFamily;
                status.FontSize=description.FontSize;
                status.LineHeight=description.LineHeight;
                status.FontWeight=FontWeight.Normal;
                content.Children.Add(status);
            }
            var card=new Border {Child=content,Padding=new Thickness(14,12),CornerRadius=new CornerRadius(6),
                Background=SkinPalette.Brush(Color.Parse("#C4202225")),BorderThickness=new Thickness(1),
                BorderBrush=SkinPalette.Brush(Color.Parse("#65513E"))};
            action.HorizontalAlignment=HorizontalAlignment.Stretch;
            action.VerticalAlignment=VerticalAlignment.Stretch;
            action.Template=new Avalonia.Controls.Templates.FuncControlTemplate<Button>((_,_)=>card);
            void UpdateEdge()
            {
                bool highlight=action.IsPointerOver || action.IsFocused;
                card.BorderBrush=SkinPalette.Brush(Color.Parse(highlight?"#D3A06B":"#65513E"));
                card.Background=SkinPalette.Brush(Color.Parse(highlight?"#E2322A25":"#C4202225"));
            }
            action.PointerEntered+=(_,_)=>UpdateEdge();
            action.PointerExited+=(_,_)=>UpdateEdge();
            action.GotFocus+=(_,_)=>UpdateEdge();
            action.LostFocus+=(_,_)=>UpdateEdge();
            Grid.SetColumn(action,column);pair.Children.Add(action);
        }
        AddCard(0,_joinCardTitle,MultiJoinText,MultiJoin,_join.LinkGlyph!,null);
        AddCard(2,_hostCardTitle,MultiHostText,MultiHost,_host.LinkGlyph!,MultiHostState);
        MultiPage.SizeChanged+=(_,e)=>{
            if(_multiplayer) PagePanel.Height=Canvas.GetTop(MultiPage)-Canvas.GetTop(PagePanel)+e.NewSize.Height+16;
        };
    }

    private void FitTranslatedToolbar()
    {
        // a hidden tab (the bots tab in friend mode) takes no room
        FButton[] tabs = new[] {NavHome, TabNews, TabNotes, TabServer, NavMulti, TabAi, TabSettings}.Where(t => t.IsVisible).ToArray();
        const double start = 175, end = 916, padding = 29;
        var widths = new double[tabs.Length];
        double total, size = 16;
        while (true)
        {
            total = 0;
            for (int i = 0; i < tabs.Length; i++)
            {
                widths[i] = padding + Math.Ceiling(SkinText.Measure((tabs[i].Text ?? "").ToUpperInvariant(), SkinFonts.SectionFace, size));
                total += widths[i];
            }
            if (total <= end-start || size <= 10) break;
            size -= .25;
        }
        double x = start;
        double extra = Math.Max(0, end-start-total) / tabs.Length;
        for (int i = 0; i < tabs.Length; i++)
        {
            tabs[i].ToolbarTextSize = size;
            tabs[i].Width = widths[i] + extra;
            Canvas.SetLeft(tabs[i], x);
            x += tabs[i].Width;
            tabs[i].InvalidateVisual();
        }
    }

    private void TranslateRaidHome()
    {
        _changeRealm.Text=RaidStrings.T("realm");
        _join.Text=L.T("btn.join");
        _host.Text=L.T("btn.host");
        _toolsTitle.Text=RaidStrings.T("tools").ToUpperInvariant();
        _latest.Text=RaidStrings.T("news").ToUpperInvariant();
        // the two headings share one size; long translations (Russian) or a wide fallback font shrink both so Latest news ends
        // before Quick tools starts
        double headingSize=22;
        while(headingSize>12)
        {
            _latest.FontSize=_toolsTitle.FontSize=headingSize;
            _latest.InvalidateMeasure();
            _latest.Measure(Size.Infinity);
            if(_latest.DesiredSize.Width<=TileWidth) break;
            headingSize-=1;
        }
        string[] titles={TabName(TabId.Notes),L.T("nav.multi"),RaidStrings.T("server"),L.T("ai.box")};
        for (int i = 0; i < titles.Length; i++)
        {
            _captions[i].Text = titles[i].ToUpperInvariant();
            AutomationProperties.SetName(_tiles[i], titles[i]);
        }

        // Measure the actual shaped labels, including fallback fonts. Keep all
        // four at one size and let Avalonia position the natural font baseline.
        const double available = TileWidth - 2 * CaptionInset - CaptionIconAndGap - 2;
        for (double size = 18; size >= 10; size -= 0.5)
        {
            bool fits = true;
            foreach (var caption in _captions)
            {
                caption.FontSize = size;
                caption.Measure(Size.Infinity);
                fits &= caption.DesiredSize.Width <= available && caption.DesiredSize.Height <= 30;
            }
            if (fits) break;
        }
    }
}
