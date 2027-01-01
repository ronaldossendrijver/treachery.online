namespace Treachery.Test;

[TestClass]
[DoNotParallelize]
public sealed class ActionPanelTests
{
    [TestMethod]
    public void SimpleActionMappingRendersAndSubmits()
    {
        using var test = new ComponentTestContext();
        AllianceBroken? submitted = null;
        test.Client.Actions.Returns([typeof(AllianceBroken)]);
        test.Client.IsObserver.Returns(true);
        test.Client.RequestGameEvent(Arg.Do<AllianceBroken>(value => submitted = value))
            .Returns(Task.FromResult<string?>(null));

        var component = test.RenderContext.Render<ActionPanel>();

        Assert.Contains("Break your current alliance?", component.Markup);
        Assert.AreEqual("Break", component.Find("button").TextContent);
        Assert.IsTrue(component.Find("button").HasAttribute("disabled"));
        Assert.IsNull(submitted);
    }

    [TestMethod]
    public void AutomationDialogHidesWhenPlayerDisappearsEvenWithCachedAction()
    {
        var game = new Game();
        game.Players.Add(new Player(game, Faction.Green));
        using var test = new ComponentTestContext(game);
        test.Client.Actions.Returns([typeof(AutomationConfigured)]);
        var dialog = test.RenderContext.Render<AutomationDialogComponent>();
        Assert.HasCount(1, dialog.FindAll("button[data-dialog-target='#automationModal']"));

        test.Client.Player.Returns((Player?)null);
        dialog.Render();

        Assert.IsEmpty(dialog.FindAll("button[data-dialog-target='#automationModal']"));
        Assert.IsEmpty(dialog.FindComponents<AutomationConfiguredComponent>());
    }

    [TestMethod]
    public void AutomationFormDoesNotRenderWithoutAPlayer()
    {
        using var test = new ComponentTestContext();

        var component = test.RenderContext.Render<AutomationConfiguredComponent>();

        Assert.AreEqual(string.Empty, component.Markup.Trim());
    }
}
