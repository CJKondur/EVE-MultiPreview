using System.Drawing;
using System.Linq;
using EveMultiPreview.Services;
using Point = System.Drawing.Point;

namespace EveMultiPreview.Tests;

/// <summary>IDEAS #36: the arithmetic of align, distribute, match size and nudge. Pure: rectangles in, rectangles out.</summary>
public class LayoutAlignTests
{
    private static (string Name, Rectangle Rect) Item(string name, int x, int y, int w, int h) => (name, new Rectangle(x, y, w, h));

    private static Rectangle[] Rects(System.Collections.Generic.IEnumerable<(string Name, Rectangle Rect)> items) =>
        items.Select(i => i.Rect).ToArray();

    private static readonly (string Name, Rectangle Rect)[] Three =
    {
        Item("Fixture A", 100, 40, 200, 100),
        Item("Fixture B", 400, 300, 120, 60),
        Item("Fixture C", 250, 150, 160, 90),
    };

    // ── align ────────────────────────────────────────────────────────────

    [Fact]
    public void AlignLeft_GivesEveryoneTheLeftmostLeftEdge_AndChangesNothingElse()
    {
        var result = LayoutAlign.AlignLeft(Three);
        Assert.Equal(new[] { 100, 100, 100 }, result.Select(r => r.Rect.X));
        Assert.Equal(Three.Select(i => i.Rect.Y), result.Select(r => r.Rect.Y));
        Assert.Equal(Three.Select(i => i.Rect.Size), result.Select(r => r.Rect.Size));
        Assert.Equal(Three.Select(i => i.Name), result.Select(r => r.Name));
    }

    [Fact]
    public void AlignRight_LinesUpTheRightEdges_OnTheRightmostOne_WhateverTheWidths()
    {
        var result = LayoutAlign.AlignRight(Three);
        Assert.Equal(new[] { 520, 520, 520 }, result.Select(r => r.Rect.Right));     // B's right edge, 400 + 120
        Assert.Equal(Three.Select(i => i.Rect.Width), result.Select(r => r.Rect.Width));
        Assert.Equal(Three.Select(i => i.Rect.Y), result.Select(r => r.Rect.Y));
    }

    [Fact]
    public void AlignTop_AndAlignBottom_UseTheTopmostTopAndTheLowestBottom()
    {
        Assert.Equal(new[] { 40, 40, 40 }, LayoutAlign.AlignTop(Three).Select(r => r.Rect.Y));
        var bottom = LayoutAlign.AlignBottom(Three);
        Assert.Equal(new[] { 360, 360, 360 }, bottom.Select(r => r.Rect.Bottom));       // B's bottom, 300 + 60
        Assert.Equal(Three.Select(i => i.Rect.X), bottom.Select(r => r.Rect.X));
        Assert.Equal(Three.Select(i => i.Rect.Height), bottom.Select(r => r.Rect.Height));
    }

    [Fact]
    public void Align_NeedsTwo_OneItemIsGivenBackUnchanged()
    {
        var one = new[] { Three[0] };
        foreach (var op in new[] { AlignOp.Left, AlignOp.Right, AlignOp.Top, AlignOp.Bottom, AlignOp.MatchWidth, AlignOp.MatchHeight })
            Assert.Equal(Rects(one), Rects(LayoutAlign.Apply(op, one)));
        Assert.Empty(LayoutAlign.AlignLeft(System.Array.Empty<(string, Rectangle)>()));
    }

    [Fact]
    public void Align_WithEveryoneAlreadyThere_ChangesNothing()
    {
        var aligned = new[] { Item("Fixture A", 50, 10, 100, 80), Item("Fixture B", 50, 200, 100, 80) };
        Assert.Equal(Rects(aligned), Rects(LayoutAlign.AlignLeft(aligned)));
        Assert.Equal(Rects(aligned), Rects(LayoutAlign.AlignRight(aligned)));          // equal widths: left and right are the same line
    }

    // ── distribute ───────────────────────────────────────────────────────

    [Fact]
    public void DistributeH_GivesEqualGaps_BetweenTheTwoThatStay()
    {
        var items = new[] { Item("Fixture A", 0, 5, 100, 50), Item("Fixture B", 10, 7, 100, 50), Item("Fixture C", 400, 9, 100, 50) };
        var result = LayoutAlign.DistributeH(items);
        Assert.Equal(new[] { 0, 200, 400 }, result.Select(r => r.Rect.X));              // gaps of 100
        Assert.Equal(new[] { 5, 7, 9 }, result.Select(r => r.Rect.Y));                  // only x changes
    }

    [Fact]
    public void DistributeH_WithDifferentWidths_EqualisesTheGaps_NotTheCentres()
    {
        var items = new[] { Item("Fixture A", 0, 0, 100, 40), Item("Fixture B", 10, 0, 10, 40), Item("Fixture C", 200, 0, 100, 40) };
        var result = LayoutAlign.DistributeH(items).Select(r => r.Rect).ToArray();
        Assert.Equal(new[] { 0, 145, 200 }, result.Select(r => r.X));
        Assert.Equal(result[1].Left - result[0].Right, result[2].Left - result[1].Right);  // 45 and 45
    }

    [Fact]
    public void Distribute_GoesByWhereTheyStand_NotByTheOrderGiven_AndKeepsTheOrderOfTheResult()
    {
        var items = new[] { Item("Fixture C", 400, 0, 100, 40), Item("Fixture A", 0, 0, 100, 40), Item("Fixture B", 10, 0, 100, 40) };
        var result = LayoutAlign.DistributeH(items);
        Assert.Equal(new[] { "Fixture C", "Fixture A", "Fixture B" }, result.Select(r => r.Name));
        Assert.Equal(new[] { 400, 0, 200 }, result.Select(r => r.Rect.X));
    }

    [Fact]
    public void Distribute_OfItemsWiderThanTheSpan_OverlapsThemEqually()
    {
        var items = new[] { Item("Fixture A", 0, 0, 100, 40), Item("Fixture B", 50, 0, 100, 40), Item("Fixture C", 60, 0, 100, 40) };
        var result = LayoutAlign.DistributeH(items).Select(r => r.Rect).ToArray();
        Assert.Equal(new[] { 0, 30, 60 }, result.Select(r => r.X));
        Assert.Equal(result[0].Right - result[1].Left, result[1].Right - result[2].Left);    // 70 and 70
    }

    [Fact]
    public void Distribute_WithRounding_StillEndsExactlyOnTheLastEdge()
    {
        var items = new[]
        {
            Item("Fixture A", 0, 0, 10, 10), Item("Fixture B", 1, 0, 10, 10), Item("Fixture C", 2, 0, 10, 10), Item("Fixture D", 91, 0, 10, 10),
        };
        var result = LayoutAlign.DistributeH(items).Select(r => r.Rect).ToArray();
        Assert.Equal(0, result[0].Left);
        Assert.Equal(101, result[3].Right);                                                  // the span is kept
        Assert.Equal(new[] { 0, 30, 61, 91 }, result.Select(r => r.X));                      // 61 / 3 = 20.33 per gap, rounded per item
    }

    [Fact]
    public void DistributeV_UsesTopAndBottom_AndChangesOnlyY()
    {
        var items = new[] { Item("Fixture A", 7, 0, 50, 100), Item("Fixture B", 8, 20, 50, 100), Item("Fixture C", 9, 400, 50, 100) };
        var result = LayoutAlign.DistributeV(items);
        Assert.Equal(new[] { 0, 200, 400 }, result.Select(r => r.Rect.Y));
        Assert.Equal(new[] { 7, 8, 9 }, result.Select(r => r.Rect.X));
    }

    [Fact]
    public void Distribute_NeedsThree_TwoItemsAreGivenBackUnchanged()
    {
        var two = new[] { Three[0], Three[1] };
        Assert.Equal(Rects(two), Rects(LayoutAlign.DistributeH(two)));
        Assert.Equal(Rects(two), Rects(LayoutAlign.DistributeV(two)));
        Assert.Equal(3, LayoutAlign.MinItems(AlignOp.DistributeH));
        Assert.Equal(2, LayoutAlign.MinItems(AlignOp.Left));
        Assert.Equal(1, LayoutAlign.MinItems(AlignOp.Nudge));
    }

    [Fact]
    public void Distribute_OfItemsAtTheSameSpot_KeepsTheOrderGiven()
    {
        var items = new[] { Item("Fixture A", 0, 0, 50, 40), Item("Fixture B", 0, 0, 50, 40), Item("Fixture C", 300, 0, 50, 40) };
        Assert.Equal(new[] { 0, 150, 300 }, LayoutAlign.DistributeH(items).Select(r => r.Rect.X));
    }

    // ── match size ───────────────────────────────────────────────────────

    [Fact]
    public void MatchWidth_CopiesTheFirstItemsWidth_AndKeepsCornersAndHeights()
    {
        var result = LayoutAlign.MatchWidth(Three);
        Assert.Equal(new[] { 200, 200, 200 }, result.Select(r => r.Rect.Width));
        Assert.Equal(Three.Select(i => i.Rect.Location), result.Select(r => r.Rect.Location));
        Assert.Equal(Three.Select(i => i.Rect.Height), result.Select(r => r.Rect.Height));
        Assert.Equal(new[] { 120, 120, 120 }, LayoutAlign.MatchWidth(new[] { Three[1], Three[0], Three[2] }).Select(r => r.Rect.Width));
    }

    [Fact]
    public void MatchHeight_CopiesTheFirstItemsHeight()
    {
        var result = LayoutAlign.MatchHeight(new[] { Three[2], Three[0], Three[1] });
        Assert.Equal(new[] { 90, 90, 90 }, result.Select(r => r.Rect.Height));
        Assert.Equal(new[] { 160, 200, 120 }, result.Select(r => r.Rect.Width));
    }

    [Fact]
    public void MatchWidth_WithTheAspectLock_KeepsEachOnesOwnShape()
    {
        var items = new[] { Item("Fixture A", 0, 0, 300, 100), Item("Fixture B", 5, 6, 200, 100), Item("Fixture C", 9, 9, 100, 200) };
        var result = LayoutAlign.MatchWidth(items, keepAspect: true).Select(r => r.Rect).ToArray();
        Assert.Equal(new[] { 300, 300, 300 }, result.Select(r => r.Width));
        Assert.Equal(new[] { 100, 150, 600 }, result.Select(r => r.Height));               // 2:1 and 1:2 keep their ratios
        Assert.Equal(new[] { new Point(0, 0), new Point(5, 6), new Point(9, 9) }, result.Select(r => r.Location));
        Assert.Equal(new[] { 100, 100, 200 }, LayoutAlign.MatchWidth(items).Select(r => r.Rect.Height));   // without the lock they do not
    }

    [Fact]
    public void MatchHeight_WithTheAspectLock_KeepsEachOnesOwnShape()
    {
        var items = new[] { Item("Fixture A", 0, 0, 300, 100), Item("Fixture B", 0, 0, 200, 100), Item("Fixture C", 0, 0, 100, 200) };
        var result = LayoutAlign.MatchHeight(items, keepAspect: true).Select(r => r.Rect).ToArray();
        Assert.Equal(new[] { 100, 100, 100 }, result.Select(r => r.Height));
        Assert.Equal(new[] { 300, 200, 50 }, result.Select(r => r.Width));
    }

    [Fact]
    public void Match_WithAnEmptyShape_DoesNotDivideByZero()
    {
        var items = new[] { Item("Fixture A", 0, 0, 100, 50), Item("Fixture B", 0, 0, 0, 40) };
        Assert.Equal(40, LayoutAlign.MatchWidth(items, keepAspect: true)[1].Rect.Height);   // no ratio: the height stays
        Assert.Equal(100, LayoutAlign.MatchWidth(items, keepAspect: true)[1].Rect.Width);
    }

    // ── nudge ────────────────────────────────────────────────────────────

    [Fact]
    public void Nudge_MovesEveryPlace_AndNeedsOnlyOne()
    {
        var one = new[] { Three[1] };
        Assert.Equal(new Rectangle(390, 305, 120, 60), LayoutAlign.Nudge(one, -10, 5)[0].Rect);
        var all = LayoutAlign.Nudge(Three, 1, -1);
        Assert.Equal(Three.Select(i => new Rectangle(i.Rect.X + 1, i.Rect.Y - 1, i.Rect.Width, i.Rect.Height)), all.Select(r => r.Rect));
    }

    // ── clamp ────────────────────────────────────────────────────────────

    private static readonly Rectangle[] OneScreen = { new(0, 0, 1920, 1040) };
    private static readonly Rectangle[] TwoScreens = { new(0, 0, 1000, 800), new(1000, 0, 1000, 800) };

    [Fact]
    public void Clamp_PullsARectBackIntoItsWorkArea_KeepingTheSize()
    {
        Assert.Equal(new Rectangle(1720, 940, 200, 100), LayoutAlign.Clamp(new Rectangle(1900, 1000, 200, 100), OneScreen));
        Assert.Equal(new Rectangle(0, 0, 200, 100), LayoutAlign.Clamp(new Rectangle(-30, -50, 200, 100), OneScreen));
        Assert.Equal(new Rectangle(300, 200, 200, 100), LayoutAlign.Clamp(new Rectangle(300, 200, 200, 100), OneScreen));   // inside: untouched
    }

    [Fact]
    public void Clamp_ChoosesTheScreenItOverlapsMost_OrTheNearestWhenItOverlapsNone()
    {
        Assert.Equal(new Rectangle(1000, 100, 200, 100), LayoutAlign.Clamp(new Rectangle(950, 100, 200, 100), TwoScreens));   // 150 px on the right screen
        Assert.Equal(new Rectangle(800, 100, 200, 100), LayoutAlign.Clamp(new Rectangle(900, 100, 200, 100), TwoScreens));    // 100 px left, 100 px right: the first
        Assert.Equal(new Rectangle(0, 100, 200, 100), LayoutAlign.Clamp(new Rectangle(-20000, 100, 200, 100), TwoScreens));
        Assert.Equal(new Rectangle(1800, 700, 200, 100), LayoutAlign.Clamp(new Rectangle(20000, 5000, 200, 100), TwoScreens));
    }

    [Fact]
    public void Clamp_OfARectLargerThanTheArea_StartsAtItsNearEdge()
    {
        Assert.Equal(new Rectangle(0, 0, 3000, 2000), LayoutAlign.Clamp(new Rectangle(100, 100, 3000, 2000), OneScreen));
        Assert.Equal(new Rectangle(50, 60, 200, 100), LayoutAlign.Clamp(new Rectangle(50, 60, 200, 100), System.Array.Empty<Rectangle>()));
    }

    [Fact]
    public void Apply_WithWorkAreas_StopsANudgeAtTheEdge_AndWithoutThemDoesNot()
    {
        var items = new[] { Item("Fixture A", 1700, 100, 200, 100) };
        Assert.Equal(1720, LayoutAlign.Apply(AlignOp.Nudge, items, 50, 0, areas: OneScreen)[0].Rect.X);   // 1750 would stick out
        Assert.Equal(1750, LayoutAlign.Apply(AlignOp.Nudge, items, 50, 0)[0].Rect.X);
    }

    [Fact]
    public void Apply_OfAMatchThatGrowsPastTheEdge_MovesTheGrownOneBackIn_AndKeepsItsSize()
    {
        var items = new[] { Item("Fixture A", 0, 0, 1700, 100), Item("Fixture B", 1000, 5, 200, 100) };
        var result = LayoutAlign.Apply(AlignOp.MatchWidth, items, areas: OneScreen);
        Assert.Equal(new Rectangle(220, 5, 1700, 100), result[1].Rect);                                    // 1000 + 1700 > 1920: x = 1920 - 1700
    }

    [Fact]
    public void Apply_BelowTheMinimum_ChangesNothing_EvenWithWorkAreas()
    {
        var outside = new[] { Item("Fixture A", 5000, 5000, 200, 100), Item("Fixture B", 5100, 5100, 200, 100) };
        Assert.Equal(Rects(outside), Rects(LayoutAlign.Apply(AlignOp.DistributeH, outside, areas: OneScreen)));
    }

    // ── the floor and the work area hold a Match, and a distribution ends on the farthest edge ──

    private static readonly Size Floor = new(80, 50);

    [Fact]
    public void Match_WithTheAspectLock_RaisesAShapeThatFellBelowTheFloor_KeepingItsRatio()
    {
        // B is 400x100 (4:1). Matching the width to A's 40 would make it 40x10: under the 80x50 floor on both sides.
        var items = new[] { Item("Fixture A", 0, 0, 40, 30), Item("Fixture B", 100, 0, 400, 100) };
        var result = LayoutAlign.Apply(AlignOp.MatchWidth, items, keepAspect: true, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.True(result.Width >= Floor.Width && result.Height >= Floor.Height, $"{result.Size} is under the floor");
        Assert.Equal(4.0, (double)result.Width / result.Height, 1);                       // the ratio is kept: 200x50
        Assert.Equal(new Size(200, 50), result.Size);
        // The control: with no floor handed in it is the plain match.
        Assert.Equal(new Size(40, 10), LayoutAlign.Apply(AlignOp.MatchWidth, items, keepAspect: true, areas: OneScreen)[1].Rect.Size);
    }

    [Fact]
    public void Match_WithoutTheLock_HoldsOnlyTheSideItSet_ToTheFloor()
    {
        var items = new[] { Item("Fixture A", 0, 0, 40, 30), Item("Fixture B", 100, 0, 400, 20) };
        var width = LayoutAlign.Apply(AlignOp.MatchWidth, items, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.Equal(new Size(80, 20), width.Size);                                        // the width is raised; B's own height was never the Match's to change
        var height = LayoutAlign.Apply(AlignOp.MatchHeight, items, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.Equal(new Size(400, 50), height.Size);                                      // the height is raised to 50, the width stays
    }

    [Fact]
    public void Match_CannotMakeAThumbnailBiggerThanTheWorkArea_WithOrWithoutTheLock()
    {
        var items = new[] { Item("Fixture A", 0, 0, 3000, 1500), Item("Fixture B", 100, 100, 400, 200) };
        var locked = LayoutAlign.Apply(AlignOp.MatchWidth, items, keepAspect: true, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.True(locked.Width <= 1920 && locked.Height <= 1040, $"{locked.Size} outside the work area");
        Assert.Equal(2.0, (double)locked.Width / locked.Height, 1);                        // scaled down, the ratio kept
        Assert.Equal(new Size(1920, 960), locked.Size);   // 3000 x 1500 cut to the 1920 wide area
        Assert.True(OneScreen[0].Contains(locked), "and the place is inside it");

        var free = LayoutAlign.Apply(AlignOp.MatchWidth, items, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.Equal(new Size(1920, 200), free.Size);                                      // the width only, capped; the height is B's own
        var tall = LayoutAlign.Apply(AlignOp.MatchHeight, new[] { Item("Fixture A", 0, 0, 100, 5000), Item("Fixture B", 0, 0, 100, 100) }, areas: OneScreen, floor: Floor)[1].Rect;
        Assert.Equal(1040, tall.Height);
    }

    [Fact]
    public void Match_WhenTheFloorIsBiggerThanTheWorkArea_TheAreaWins()
    {
        var tiny = new[] { new Rectangle(0, 0, 60, 40) };
        var items = new[] { Item("Fixture A", 0, 0, 30, 20), Item("Fixture B", 0, 0, 90, 60) };
        var result = LayoutAlign.Apply(AlignOp.MatchWidth, items, keepAspect: true, areas: tiny, floor: Floor)[1].Rect;
        Assert.True(result.Width <= 60 && result.Height <= 40, $"{result.Size}");
    }

    [Fact]
    public void Distribute_EndsOnTheFarthestEdge_NotOnTheLastOnesByItsLeftEdge()
    {
        // B starts after A but reaches farthest; C starts last and is narrow: the span must still end at B's right edge, 310.
        var items = new[] { Item("Fixture A", 0, 0, 100, 40), Item("Fixture B", 10, 0, 300, 40), Item("Fixture C", 200, 0, 50, 40) };
        var result = LayoutAlign.DistributeH(items).Select(r => r.Rect).ToArray();
        Assert.Equal(0, result.Min(r => r.Left));
        Assert.Equal(310, result[2].Right);                                                // the last one ends on B's original right edge, not on its own 250
        Assert.Equal(new[] { 0, 30, 260 }, result.Select(r => r.X));
        Assert.Equal(result[1].Left - result[0].Right, result[2].Left - result[1].Right);   // equal gaps (-70 and -70)

        var tall = new[] { Item("Fixture A", 0, 0, 40, 100), Item("Fixture B", 0, 10, 40, 300), Item("Fixture C", 0, 200, 40, 50) };
        var vertical = LayoutAlign.DistributeV(tall).Select(r => r.Rect).ToArray();
        Assert.Equal(310, vertical[2].Bottom);
        Assert.Equal(new[] { 0, 30, 260 }, vertical.Select(r => r.Y));
    }
}
