using System.Text.Json;
using System.Windows;
using Cutout.Widgets;
using Xunit;

namespace Cutout.Tests;

/// <summary>
/// The widget bridge, which is the boundary that makes installing a third-party widget
/// safe. These assert the two properties the design rests on: a widget cannot fire an
/// action without a real user gesture, and it cannot claim interactive area outside its
/// own cell.
/// </summary>
public class WidgetBridgeTests
{
    private static InstalledWidget Widget(params string[] capabilities) => new(
        FolderName: "test",
        RootPath: @"C:\widgets\test",
        Manifest: new WidgetManifest
        {
            Id = "test",
            Actions = [new WidgetActionDeclaration { Id = "refresh", Label = "Refresh" }]
        },
        GrantedCapabilities: capabilities.ToHashSet(StringComparer.Ordinal));

    private static string Message(object payload) => JsonSerializer.Serialize(payload);

    private static readonly Rect Cell = new(0, 0, 200, 100);

    [Fact]
    public void Action_with_a_valid_gesture_token_is_dispatched()
    {
        var bridge = new WidgetBridge();
        WidgetActionRequest? dispatched = null;
        bridge.ActionRequested += (_, r) => dispatched = r;

        var token = bridge.IssueGestureToken("inst");
        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst",
            Message(new { kind = "invokeAction", actionId = "refresh", token }), Cell);

        Assert.NotNull(dispatched);
        Assert.Equal("refresh", dispatched!.ActionId);
    }

    [Fact]
    public void Action_with_a_forged_token_is_refused()
    {
        // The property that stops a widget firing bound commands from a timer.
        var bridge = new WidgetBridge();
        var dispatched = false;
        bridge.ActionRequested += (_, _) => dispatched = true;

        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst",
            Message(new { kind = "invokeAction", actionId = "refresh", token = "forged" }), Cell);

        Assert.False(dispatched);
    }

    [Fact]
    public void A_token_cannot_be_replayed()
    {
        var bridge = new WidgetBridge();
        var count = 0;
        bridge.ActionRequested += (_, _) => count++;

        var token = bridge.IssueGestureToken("inst");
        var message = Message(new { kind = "invokeAction", actionId = "refresh", token });

        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst", message, Cell);
        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst", message, Cell);

        Assert.Equal(1, count);
    }

    [Fact]
    public void A_token_minted_for_another_instance_is_refused()
    {
        var bridge = new WidgetBridge();
        var dispatched = false;
        bridge.ActionRequested += (_, _) => dispatched = true;

        var token = bridge.IssueGestureToken("other-instance");
        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst",
            Message(new { kind = "invokeAction", actionId = "refresh", token }), Cell);

        Assert.False(dispatched);
    }

    [Fact]
    public void An_undeclared_action_is_refused_even_with_a_valid_token()
    {
        // Stops a widget guessing ids the user may have bound to something interesting.
        var bridge = new WidgetBridge();
        var dispatched = false;
        bridge.ActionRequested += (_, _) => dispatched = true;

        var token = bridge.IssueGestureToken("inst");
        bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst",
            Message(new { kind = "invokeAction", actionId = "not-declared", token }), Cell);

        Assert.False(dispatched);
    }

    [Fact]
    public void Actions_require_the_actions_capability()
    {
        var bridge = new WidgetBridge();
        var dispatched = false;
        bridge.ActionRequested += (_, _) => dispatched = true;

        var token = bridge.IssueGestureToken("inst");
        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new { kind = "invokeAction", actionId = "refresh", token }), Cell);

        Assert.False(dispatched);
    }

    [Fact]
    public void A_rect_claiming_the_whole_band_is_clamped_to_the_cell()
    {
        // Unclamped this is a desktop denial of service: the widget makes a strip of
        // screen permanently unclickable.
        var bridge = new WidgetBridge();
        IReadOnlyList<WidgetRect>? reported = null;
        bridge.LayoutReported += (_, r) => reported = r.Rects;

        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new
            {
                kind = "reportLayout",
                rects = new[] { new { x = -5000.0, y = -5000.0, width = 10000.0, height = 10000.0 } }
            }), Cell);

        Assert.NotNull(reported);
        var rect = Assert.Single(reported!);
        Assert.Equal(Cell.Width, rect.Width);
        Assert.Equal(Cell.Height, rect.Height);
        Assert.Equal(Cell.Left, rect.X);
    }

    [Fact]
    public void A_rect_entirely_outside_the_cell_is_dropped()
    {
        var bridge = new WidgetBridge();
        IReadOnlyList<WidgetRect>? reported = null;
        bridge.LayoutReported += (_, r) => reported = r.Rects;

        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new
            {
                kind = "reportLayout",
                rects = new[] { new { x = 9000.0, y = 9000.0, width = 50.0, height = 50.0 } }
            }), Cell);

        Assert.NotNull(reported);
        Assert.Empty(reported!);
    }

    [Fact]
    public void Layout_requires_the_interactive_capability()
    {
        var bridge = new WidgetBridge();
        var reported = false;
        bridge.LayoutReported += (_, _) => reported = true;

        bridge.HandleMessage(Widget(), "inst",
            Message(new
            {
                kind = "reportLayout",
                rects = new[] { new { x = 0.0, y = 0.0, width = 10.0, height = 10.0 } }
            }), Cell);

        Assert.False(reported);
    }

    [Fact]
    public void A_report_carries_the_instance_that_sent_it()
    {
        // The instance id must come from the host's own knowledge of the sender, never
        // from the message -- and it must survive an empty report, which is the only way
        // a widget can say it has stopped being clickable.
        var bridge = new WidgetBridge();
        WidgetLayoutReport? reported = null;
        bridge.LayoutReported += (_, r) => reported = r;

        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new { kind = "reportLayout", rects = Array.Empty<object>() }), Cell);

        Assert.NotNull(reported);
        Assert.Equal("inst", reported!.InstanceId);
        Assert.Empty(reported.Rects);
    }

    [Fact]
    public void Reporting_no_rects_at_all_still_reports()
    {
        // cutout.reportLayout() with no argument omits the array entirely. Treating that
        // as an ignorable message left the widget's previous rects capturing clicks over
        // controls it had already removed.
        var bridge = new WidgetBridge();
        WidgetLayoutReport? reported = null;
        bridge.LayoutReported += (_, r) => reported = r;

        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new { kind = "reportLayout" }), Cell);

        Assert.NotNull(reported);
        Assert.Empty(reported!.Rects);
    }

    [Fact]
    public void A_report_cannot_claim_another_widgets_instance_id()
    {
        var bridge = new WidgetBridge();
        WidgetLayoutReport? reported = null;
        bridge.LayoutReported += (_, r) => reported = r;

        bridge.HandleMessage(Widget(WidgetCapabilities.Interactive), "inst",
            Message(new
            {
                kind = "reportLayout",
                instanceId = "victim",
                rects = new[] { new { x = 0.0, y = 0.0, width = 10.0, height = 10.0 } }
            }), Cell);

        Assert.Equal("inst", reported!.InstanceId);
        Assert.All(reported.Rects, r => Assert.Equal("inst", r.InstanceId));
    }

    [Fact]
    public void Malformed_json_is_ignored_rather_than_throwing()
    {
        var bridge = new WidgetBridge();
        var exception = Record.Exception(() =>
            bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst", "{not json", Cell));

        Assert.Null(exception);
    }

    [Fact]
    public void An_unknown_message_kind_is_ignored()
    {
        var bridge = new WidgetBridge();
        var exception = Record.Exception(() =>
            bridge.HandleMessage(Widget(WidgetCapabilities.Actions), "inst",
                Message(new { kind = "exploit", payload = "x" }), Cell));

        Assert.Null(exception);
    }
}
