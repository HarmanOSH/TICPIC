using System.Windows;
using Ticpic.App.Models;
using Ticpic.App.Native;

namespace Ticpic.App.Views;

public partial class RegionOutlineWindow : Window
{
    public RegionOutlineWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => NativeMethods.ExcludeFromCapture(this);
        ShowActivated = false;
    }

    public void Place(RecordingRegion region)
    {
        NativeMethods.PlacePhysical(this, region.X, region.Y, region.Width, region.Height);
        Show();
    }
}
