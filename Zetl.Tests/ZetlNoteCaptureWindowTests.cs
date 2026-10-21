extern alias ZetlApp;

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Xunit;
using static ZETL.Tests.ZetlTestSupport;
using NoteCaptureWindow = ZetlApp::ZETL.NoteCaptureWindow;

namespace ZETL.Tests;

public sealed class ZetlNoteCaptureWindowTests
{
    [AvaloniaTheory]
    [InlineData("copy", false)]
    [InlineData("copy", true)]
    [InlineData("cut", false)]
    [InlineData("cut", true)]
    public void SaveCreatesTheProjectAndNestedBucketsInOneCapture(string source, bool shifted)
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        fixture.SelectNewProject();
        fixture.Control<TextBox>("newProjectNameBox").Text = "Fresh";
        Assert.True(fixture.Control<StackPanel>("inlineBucketPanel").IsVisible);
        fixture.SelectBucket("Capture");
        fixture.CreateBucket("Research", inside: true);
        // Deliberately duplicate a default bucket's name: the note must use
        // the selected draft id rather than the first matching name.
        fixture.CreateBucket("Capture", inside: true);
        Assert.Equal("Capture", window.SelectedBucketName);
        Assert.Single(fixture.Store.State.Projects);
        Assert.Equal(2, window.NewProjectBuckets!.Count);
        Assert.Equal("captured note", window.NoteText);
        fixture.Click("saveButton");
        fixture.Complete(source, shifted);

        // Reload to check that both nesting and the selected destination were
        // persisted, rather than merely present in the dialog's draft.
        var reloaded = new ZetlStateStore(fixture.Path);
        var fresh = reloaded.State.Projects.Single(project => project.Name == "Fresh");
        var root = fresh.Buckets.Single(bucket => bucket.Name == "Capture" && bucket.ParentBucketId is null);
        var research = fresh.Buckets.Single(bucket => bucket.Name == "Research");
        var destination = fresh.Buckets.Single(bucket => bucket.Name == "Capture" && bucket.ParentBucketId is not null);
        Assert.Equal(root.Id, research.ParentBucketId);
        Assert.Equal(research.Id, destination.ParentBucketId);
        Assert.Empty(root.Slips);
        Assert.Equal("captured note", Assert.Single(destination.Slips).Text);
        Assert.Equal(destination.Id, fresh.ActiveBucketId);
        Assert.Equal(fresh.Id, reloaded.GetActiveProject(shifted)!.Id);
        if (source == "cut") Assert.Equal(destination.Id, fresh.QuickNoteBucketId);
        Assert.Single(fresh.Buckets.Where(ZetlStateRules.IsScratchBucket));
        Assert.Equal(2, reloaded.State.Projects.Count);
        Assert.DoesNotContain(fixture.Project.Buckets, bucket => bucket.Name == "Research");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelOrEmptySaveDoesNotPersistTheNewProjectOrItsBuckets(bool emptySave)
    {
        using var fixture = new Fixture();
        fixture.SelectNewProject();
        fixture.Control<TextBox>("newProjectNameBox").Text = "Never saved";
        fixture.CreateBucket("Draft");
        if (emptySave) fixture.Control<TextBox>("noteBox").Text = " ";
        fixture.Click(emptySave ? "saveButton" : "cancelButton");
        fixture.Complete();

        var reloaded = new ZetlStateStore(fixture.Path);
        Assert.Single(reloaded.State.Projects);
        Assert.Equal(fixture.Project.Id, reloaded.GetActiveProject()!.Id);
        Assert.DoesNotContain(reloaded.State.Projects.SelectMany(project => project.Buckets),
            bucket => bucket.Name == "Draft");
    }

    [AvaloniaFact]
    public void ReturningToNewProjectPreservesItsBucketsAndSelection()
    {
        using var fixture = new Fixture();
        fixture.SelectNewProject();
        fixture.Control<TextBox>("newProjectNameBox").Text = "Fresh";
        fixture.CreateBucket("Draft");
        var selected = fixture.Window.SelectedBucket;
        fixture.Control<ComboBox>("projectBox").SelectedItem = fixture.Project;
        Assert.Null(fixture.Window.NewProjectBuckets);
        fixture.CreateBucket("Existing bucket");
        fixture.SelectNewProject();

        Assert.Same(selected, fixture.Window.SelectedBucket);
        Assert.Equal("Fresh", fixture.Window.ProjectName);
        Assert.Same(selected, Assert.Single(fixture.Window.NewProjectBuckets!));
        Assert.Equal("captured note", fixture.Window.NoteText);
        Assert.Contains(fixture.Project.Buckets, bucket => bucket.Name == "Existing bucket");
        Assert.DoesNotContain(fixture.Project.Buckets, bucket => bucket.Name == "Draft");
        fixture.SelectBucket("Quick Note");
        fixture.Click("saveButton");
        fixture.Complete();
        var fresh = fixture.Store.State.Projects.Single(project => project.Name == "Fresh");
        Assert.Contains(fresh.Buckets, bucket => bucket.Name == "Draft");
        Assert.Equal("captured note", Assert.Single(fresh.Buckets.Single(bucket => bucket.Name == "Quick Note").Slips).Text);
    }

    [AvaloniaFact]
    public void ExistingProjectSaveDoesNotCreateTheAbandonedDraft()
    {
        using var fixture = new Fixture();
        fixture.SelectNewProject();
        fixture.CreateBucket("Draft");
        fixture.Control<ComboBox>("projectBox").SelectedItem = fixture.Project;
        fixture.CreateBucket("Existing bucket");
        fixture.Click("saveButton");
        fixture.Complete();

        var reloaded = new ZetlStateStore(fixture.Path);
        var project = Assert.Single(reloaded.State.Projects);
        Assert.Equal("captured note", Assert.Single(project.Buckets.Single(bucket => bucket.Name == "Existing bucket").Slips).Text);
        Assert.DoesNotContain(project.Buckets, bucket => bucket.Name == "Draft");
    }

    [AvaloniaFact]
    public void NewProjectScratchIsReusedAndDeletedCannotBeCreated()
    {
        using var fixture = new Fixture();
        fixture.SelectNewProject();
        fixture.CreateBucket(" scratch ", inside: true);
        Assert.True(ZetlStateRules.IsScratchBucket(fixture.Window.SelectedBucket));
        Assert.Empty(fixture.Window.NewProjectBuckets!);
        fixture.CreateBucket("Deleted");
        Assert.Empty(fixture.Window.NewProjectBuckets!);
        Assert.True(ZetlStateRules.IsScratchBucket(fixture.Window.SelectedBucket));
    }

    [AvaloniaFact]
    public void NewProjectKeepsTheConfiguredDefaultAndMapsTheReservedScratchParent()
    {
        using var fixture = new Fixture();
        fixture.Store.Defaults = new ZetlBucketDefaults(["Zulu", "Alpha", "scratch"], "Formatted", 5);
        fixture.SelectNewProject();
        Assert.Equal("Zulu", fixture.Window.SelectedBucketName);
        fixture.SelectBucket("scratch");
        fixture.CreateBucket("Child", inside: true);
        fixture.Control<TextBox>("newProjectNameBox").Text = "Fresh";
        fixture.Click("saveButton");
        fixture.Complete();

        var fresh = fixture.Store.State.Projects.Single(project => project.Name == "Fresh");
        Assert.Equal(fresh.Buckets.Single(ZetlStateRules.IsScratchBucket).Id,
            fresh.Buckets.Single(bucket => bucket.Name == "Child").ParentBucketId);
    }

    [AvaloniaFact]
    public void NewProjectLeavesRoomForTheNoteWithoutGrowingOnRepeatedSwitches()
    {
        using var fixture = new Fixture();
        fixture.Window.Show();
        var initialHeight = fixture.Window.Height;
        for (var i = 0; i < 3; i++)
        {
            fixture.SelectNewProject();
            fixture.Window.UpdateLayout();
            Assert.Equal(initialHeight + 40, fixture.Window.Height);
            Assert.True(fixture.Control<TextBox>("noteBox").Bounds.Height > 20);
            fixture.Control<ComboBox>("projectBox").SelectedItem = fixture.Project;
            Assert.Equal(initialHeight, fixture.Window.Height);
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly TempStateFile temp = new();
        public string Path => temp.Path;
        public ZetlStateStore Store { get; }
        public ZetlProject Project { get; }
        public NoteCaptureWindow Window { get; }

        public Fixture()
        {
            Store = new ZetlStateStore(temp.Path);
            Project = Store.CreateProject("Original", ["Inbox"], "Inbox");
            Window = new NoteCaptureWindow(Store, Project, Store.GetActiveBucket(), "captured note");
        }

        public T Control<T>(string name) where T : Control => Window.FindControl<T>(name)!;

        public void SelectNewProject() => Control<ComboBox>("projectBox").SelectedIndex =
            Control<ComboBox>("projectBox").ItemCount - 1;

        public void SelectBucket(string name) => Control<ComboBox>("bucketBox").SelectedItem =
            Control<ComboBox>("bucketBox").Items.Cast<BucketDisplayItem>().First(item => item.Bucket.Name == name);

        public void CreateBucket(string name, bool inside = false)
        {
            Control<TextBox>("inlineBucketNameBox").Text = name;
            Control<CheckBox>("inlineInsideCurrentBox").IsChecked = inside;
            Click("inlineCreateButton");
        }

        public void Click(string name) => Control<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        public void Complete(string source = "copy", bool shifted = false)
        {
            var coordinator = CreateShortcutCoordinator(Store, new FakeClipboard("captured note", changeToken: 1),
                new FakeNotificationSink(), out _, out _);
            coordinator.CompleteNoteCapture(
                new ZetlNoteCaptureRequest(shifted, Project, Store.GetActiveBucket(), "captured note", source, true, true),
                new ZetlNoteCaptureResult(Window.Saved, Window.NoteText, Window.StartProject, Window.CreateNewProject,
                    Window.ProjectName, Window.SelectedBucketName, Window.SelectedBucket, Window.SelectedProject,
                    Window.NewProjectBuckets));
        }

        public void Dispose()
        {
            Window.Close();
            temp.Dispose();
        }
    }
}
