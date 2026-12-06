using System.Collections.Generic;
using System.Linq;
using System.Windows;
using EveMultiPreview.SettingsUi;

namespace EveMultiPreview.Tests;

public class HelpTests
{
    [Fact]
    public void Markup_SplitsParagraphsBulletsAndBold()
    {
        var blocks = HelpMarkup.Parse("First line\nsame paragraph.\n\n- one **bold** item\n- two\n\nLast.");
        Assert.Equal(4, blocks.Count);
        var first = Assert.IsType<HelpParagraph>(blocks[0]);
        Assert.Equal("First line same paragraph.", string.Concat(first.Runs.Select(r => r.Text)));
        var bullet = Assert.IsType<HelpBullet>(blocks[1]);
        Assert.Equal(new[] { ("one ", false), ("bold", true), (" item", false) }, bullet.Runs.Select(r => (r.Text, r.Bold)));
        Assert.IsType<HelpBullet>(blocks[2]);
        Assert.IsType<HelpParagraph>(blocks[3]);
    }

    [Fact]
    public void Markup_KeepsAnUnmatchedMarkerAsText()
    {
        var runs = Assert.IsType<HelpParagraph>(HelpMarkup.Parse("2 ** 3").Single()).Runs;
        Assert.Equal("2 ** 3", string.Concat(runs.Select(r => r.Text)));
        Assert.All(runs, r => Assert.False(r.Bold));
    }

    [Fact]
    public void Markup_EmptyTextHasNoBlocks() => Assert.Empty(HelpMarkup.Parse("  \n\n "));

    /// <summary>Spec §11.3: every setting a help topic links to exists in the registry.</summary>
    [Fact]
    public void EveryLinkedItem_Exists()
    {
        var ids = SettingsRegistry.Items.Select(i => i.Id).ToHashSet();
        var broken = HelpTopics.All.SelectMany(t => t.SettingIds.Where(id => !ids.Contains(id)).Select(id => $"{t.PageId}.{t.Id} → {id}")).ToList();
        Assert.True(broken.Count == 0, "Help topics link to unknown items: " + string.Join(", ", broken));
    }

    [Fact]
    public void EveryTopicAndIntro_HasEnglish()
    {
        var en = TestStrings.English();
        var keys = HelpTopics.All.SelectMany(t => new[] { t.TitleKey, t.BodyKey })
            .Concat(HelpTopics.All.Select(t => t.PageId).Distinct().Select(HelpTopics.IntroKey));
        var missing = keys.Where(k => !en.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "Help keys with no English: " + string.Join(", ", missing));
    }

    [Fact]
    public void EveryPage_HasAnIntro()
    {
        var en = TestStrings.English();
        var missing = SettingsRegistry.AllPages.Select(p => HelpTopics.IntroKey(p.HelpId)).Distinct().Where(k => !en.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "Pages with no help intro: " + string.Join(", ", missing));
    }

    [Fact]
    public void Pane_RendersAPage() => Sta.Run(() =>
    {
        var strings = new Dictionary<string, string>
        {
            ["L.Help.test.Intro"] = "Intro text.",
            ["L.Help.test.a.Title"] = "Topic A",
            ["L.Help.test.a.Body"] = "Body with **bold**.\n\n- a bullet",
        };
        var pane = TestStyles.Apply(new HelpPane(k => strings.TryGetValue(k, out var v) ? v : null,
            new[] { new HelpTopic("test", "a", new[] { "test.setting" }), new HelpTopic("test", "missing", new string[0]) }));
        pane.ShowPage("test");
        Assert.Equal(1, pane.TopicCount);      // the topic with no strings is hidden
        Assert.True(pane.ScrollToTopicFor("test.setting"));
        Assert.False(pane.ScrollToTopicFor("unknown"));
    });

    /// <summary>Spec §9: hovering a card lands its topic at the top of the pane, not just inside it.</summary>
    [Fact]
    public void Pane_ScrollsTheTopicToTheTop() => Sta.Run(() =>
    {
        var strings = new Dictionary<string, string> { ["L.Help.test.Intro"] = "Intro." };
        var topics = new List<HelpTopic>();
        for (int i = 1; i <= 8; i++)
        {
            strings[$"L.Help.test.t{i}.Title"] = $"Topic {i}";
            strings[$"L.Help.test.t{i}.Body"] = "A short first paragraph.\n\nA short second one.";
            topics.Add(new HelpTopic("test", $"t{i}", new[] { $"s{i}" }));
        }
        var pane = TestStyles.Apply(new HelpPane(k => strings.TryGetValue(k, out var v) ? v : null, topics));
        var window = new Window { Content = pane, Width = 320, Height = 400, Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            pane.ShowPage("test");
            pane.UpdateLayout();
            Assert.True(pane.TopicTop("s5") > 300);           // below the fold at first
            Assert.True(pane.ScrollToTopicFor("s5"));
            pane.UpdateLayout();
            Assert.InRange(pane.TopicTop("s5"), -1, 1);       // its title is at the top of the pane (it used to stop near the bottom)
        }
        finally { window.Close(); }
    });

    /// <summary>Hovering another card of the topic already at the top must not snap the pane back to the topic's title.</summary>
    [Fact]
    public void Pane_KeepsItsScrollWithinATopic() => Sta.Run(() =>
    {
        var strings = new Dictionary<string, string> { ["L.Help.test.Intro"] = "Intro." };
        var topics = new List<HelpTopic>();
        for (int i = 1; i <= 8; i++)
        {
            strings[$"L.Help.test.t{i}.Title"] = $"Topic {i}";
            strings[$"L.Help.test.t{i}.Body"] = "A short first paragraph.\n\nA short second one.";
            topics.Add(new HelpTopic("test", $"t{i}", new[] { $"s{i}", $"s{i}b" }));
        }
        var pane = TestStyles.Apply(new HelpPane(k => strings.TryGetValue(k, out var v) ? v : null, topics));
        var window = new Window { Content = pane, Width = 320, Height = 400, Left = -10000, Top = -10000, WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            pane.ShowPage("test");
            pane.UpdateLayout();
            Assert.True(pane.ScrollToTopicFor("s3"));
            pane.UpdateLayout();
            var scroll = (System.Windows.Controls.ScrollViewer)pane.FindName("Scroll");
            scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 40);   // the player scrolled up a little
            pane.UpdateLayout();
            var before = pane.TopicTop("s3");
            Assert.True(pane.ScrollToTopicFor("s3b"));                   // same topic: handled, but the pane stays put
            pane.UpdateLayout();
            Assert.Equal(before, pane.TopicTop("s3"), 1);
            Assert.True(pane.ScrollToTopicFor("s2"));                    // another topic: lands at the top
            pane.UpdateLayout();
            Assert.InRange(pane.TopicTop("s2"), -1, 1);
            Assert.True(pane.ScrollToTopicFor("s3"));                    // and back again
            pane.UpdateLayout();
            Assert.InRange(pane.TopicTop("s3"), -1, 1);
        }
        finally { window.Close(); }
    });
}
