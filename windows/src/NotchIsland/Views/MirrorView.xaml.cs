using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NotchIsland.Views;

/// <summary>The camera, mirrored: check your hair before a call. Runs only while this tab shows.</summary>
public partial class MirrorView : UserControl
{
    public MirrorView()
    {
        InitializeComponent();
        // Round the video's corners.
        Frame.SizeChanged += (_, _) => Frame.Clip = new RectangleGeometry(new Rect(Frame.RenderSize), 14, 14);
    }
}
