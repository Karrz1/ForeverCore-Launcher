using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using WowForeverLauncher.App.Skin;
using WowForeverLauncher.Core.News;

namespace WowForeverLauncher.App.Main;

public sealed partial class MainWindow
{
    private readonly TextBox _notesQuery = new TextBox();

    private readonly Border _playSurface = new() {
        IsHitTestVisible = false, CornerRadius = new CornerRadius(5),
        Background = FButton.PlayGreen, BorderBrush = FButton.PlayGreenRim.Brush,
        BorderThickness = new Thickness(1)
    };

    private void PlacePlay(bool home)
    {
        _raidHome.IsVisible = home;
        PlayButton.Width=174;
        PlayButton.Height=PlayGear.Height=home ? 58 : 54;
        PlayButton.FaceWidth=PlayGear.FaceWidth=PlayButton.Width+PlayGear.Width;
        PlayGear.FaceOffset=-PlayButton.Width;
        double left = home ? 40 : 815;
        double top = home ? 304 : 625;
        var parent = (Canvas)PlayButton.Parent!;
        if (_playSurface.Parent == null)
            parent.Children.Insert(Math.Min(parent.Children.IndexOf(PlayButton), parent.Children.IndexOf(PlayGear)), _playSurface);
        _playSurface.Width = PlayButton.Width + PlayGear.Width - 2;
        _playSurface.Height = PlayButton.Height - 2;
        Canvas.SetLeft(_playSurface, left + 1);
        Canvas.SetTop(_playSurface, top + 1);
        Canvas.SetLeft(PlayButton, left);
        Canvas.SetTop(PlayButton, top);
        Canvas.SetLeft(PlayGear, left + PlayButton.Width);
        Canvas.SetTop(PlayGear, top);
        Canvas.SetLeft(UpdateButton, left);
        Canvas.SetTop(UpdateButton, home ? top+94 : top-56);
        Canvas.SetLeft(VersionText, left);
        Canvas.SetTop(VersionText, top + PlayButton.Height + (home ? 10 : 4));
    }
}
