using System.Drawing;
using Hush.Windows;
using Xunit;

namespace Hush.Tests;

public sealed class DockPlacementTests
{
    [Fact]
    public void MiniBarStaysCenteredOnTheSameEdgeWhenChangingSize()
    {
        var area = new Rectangle(0, 0, 1920, 1080);
        foreach (var edge in new[] { DockEdge.Left, DockEdge.Bottom, DockEdge.Right })
        {
            bool bottom = edge == DockEdge.Bottom;
            var bar = bottom ? new Size(94, 28) : new Size(28, 94);
            var position = new DockPosition(edge, .25);
            var location = position.Locate(area, bar, 12);
            Assert.Equal(bottom ? 480 : 270, bottom ? location.X + bar.Width / 2 : location.Y + bar.Height / 2);
            Assert.Equal(12, edge switch
            {
                DockEdge.Left => location.X,
                DockEdge.Right => area.Right - location.X - bar.Width,
                _ => area.Bottom - location.Y - bar.Height
            });
        }
    }

    [Fact]
    public void DefaultIsBottomCenterAboveTheTaskbar()
    {
        var work = new Rectangle(0, 0, 1920, 1040);
        var dock = new DockPosition();
        Assert.Equal(new Point(810, 978), dock.Locate(work, new Size(300, 50), 12));
        Assert.Equal(new Point(735, 947), dock.Locate(work, new Size(450, 75), 18));
    }

    [Fact]
    public void SidesRespectNegativeOriginsAndKeepCenterWhenResized()
    {
        var work = new Rectangle(-1920, -240, 1920, 1080);
        var left = new DockPosition(DockEdge.Left, 0.25);
        var right = left with { Edge = DockEdge.Right };
        Assert.Equal(new Point(-1908, -70), left.Locate(work, new Size(52, 200), 12));
        Assert.Equal(new Point(-64, -70), right.Locate(work, new Size(52, 200), 12));
        Assert.Equal(new Point(-372, -50), right.Locate(work, new Size(360, 160), 12));
    }

    [Fact]
    public void PositionClampsAtBothEndsAndInTinyWorkAreas()
    {
        var work = new Rectangle(20, 32, 640, 440);
        var size = new Size(200, 60);
        Assert.Equal(new Point(32, 400), new DockPosition(Offset: 0).Locate(work, size, 12));
        Assert.Equal(new Point(448, 400), new DockPosition(Offset: 1).Locate(work, size, 12));
        Assert.Equal(new Point(25, 32), new DockPosition().Locate(work, new Size(630, 500), 12));
        Assert.Equal(new Point(460, 32), DockPosition.Clamp(work, size, new Point(820, -10)));
    }

    [Fact]
    public void DragSnapsToNearestEdgeAndRemembersMonitorAndPosition()
    {
        var work = new Rectangle(1920, 0, 1200, 900);
        var dock = new Rectangle(1920, 100, 50, 250);
        var left = DockPosition.Snap(work, new Point(1932, 110), dock, "second");
        Assert.Equal(new DockPosition(DockEdge.Left, 0.25, "second"), left);
        var right = DockPosition.Snap(work, new Point(3110, 110), dock, "second");
        Assert.Equal(DockEdge.Right, right.Edge);
        var bottom = DockPosition.Snap(work, new Point(2320, 902), new Rectangle(2220, 850, 240, 50), "second");
        Assert.Equal(new DockPosition(DockEdge.Bottom, 0.35, "second"), bottom);
    }

    [Fact]
    public void RejectsMalformedPositions()
    {
        Assert.True(new DockPosition().IsValid());
        Assert.False(new DockPosition((DockEdge)9).IsValid());
        Assert.False(new DockPosition(Offset: -0.1).IsValid());
        Assert.False(new DockPosition(Offset: 1.1).IsValid());
        Assert.False(new DockPosition(Offset: double.NaN).IsValid());
        Assert.False(new DockPosition(Monitor: null!).IsValid());
        Assert.False(new DockPosition(Monitor: "bad\0name").IsValid());
    }
}
