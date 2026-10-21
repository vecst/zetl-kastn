using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using KASTN;
using Xunit;

namespace ZETL.Tests;

public class KastnNamePromptTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void NamePromptsPreserveLayoutAndInitialSelection(bool template)
    {
        using var h = new PromptHarness(template);
        Assert.Equal("Name prompt", h.Dialog.Title);
        Assert.Equal(template ? 430 : 390, h.Dialog.Width);
        Assert.Equal(190, h.Dialog.Height);
        Assert.False(h.Dialog.CanResize);
        Assert.Equal(WindowStartupLocation.CenterOwner, h.Dialog.WindowStartupLocation);
        Assert.Same(h.Owner, h.Dialog.Owner);
        Assert.Equal(new Thickness(18), h.Panel.Margin);
        Assert.Equal(8, h.Panel.Spacing);
        Assert.Equal(template ? "Project name" : "Name label", Assert.IsType<TextBlock>(h.Panel.Children[0]).Text);
        Assert.Equal("Original name", h.Input.Text);
        Assert.Same(h.Input, h.Dialog.FocusManager!.GetFocusedElement());
        Assert.Equal(h.Input.Text, h.Input.SelectedText);
        Assert.False(h.Validation.IsVisible);
        Assert.Equal(Brushes.OrangeRed, h.Validation.Foreground);
        Assert.Equal(TextWrapping.Wrap, h.Validation.TextWrapping);
        Assert.True(h.Ok.IsDefault);
        Assert.True(h.Cancel.IsCancel);
        Assert.Equal(84, h.Ok.Width);
        Assert.Equal(84, h.Cancel.Width);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NamePromptsValidateTrimmedInputAndKeepDistinctSelection(bool template)
    {
        var validated = new List<string>();
        using var h = new PromptHarness(template, validate: value =>
        {
            validated.Add(value);
            return value == "duplicate" ? "Already exists." : null;
        });
        h.Input.Text = "   ";
        h.Input.SelectionStart = h.Input.SelectionEnd = 1;
        h.Ok.Focus();
        h.Click(h.Ok);
        Assert.False(h.Response.IsCompleted);
        Assert.Empty(validated);
        Assert.Equal("Enter a value first.", h.Validation.Text);
        Assert.True(h.Validation.IsVisible);
        Assert.Same(h.Input, h.Dialog.FocusManager!.GetFocusedElement());
        Assert.Equal(1, h.Input.SelectionStart);
        Assert.Equal(1, h.Input.SelectionEnd);

        h.Input.Text = "  duplicate  ";
        h.Input.SelectionStart = h.Input.SelectionEnd = 2;
        h.Ok.Focus();
        h.Click(h.Ok);
        Assert.False(h.Response.IsCompleted);
        Assert.Equal(["duplicate"], validated);
        Assert.Equal("Already exists.", h.Validation.Text);
        Assert.True(h.Validation.IsVisible);
        Assert.Same(h.Input, h.Dialog.FocusManager!.GetFocusedElement());
        Assert.Equal(h.Input.Text, h.Input.SelectedText);

        h.Input.Text = "  Accepted  ";
        h.Click(h.Ok);
        AssertName(await h.Response.WaitAsync(TimeSpan.FromSeconds(5)), template, "Accepted");
        Assert.Equal(["duplicate", "Accepted"], validated);
    }

    [AvaloniaTheory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task NamePromptsKeyboardDefaultsReturnExpectedResults(bool template, bool accept)
    {
        using var h = new PromptHarness(template);
        h.Input.Text = "  Keyboard name  ";
        var key = accept ? PhysicalKey.Enter : PhysicalKey.Escape;
        h.Dialog.KeyPressQwerty(key, RawInputModifiers.None);
        h.Owner.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var result = await h.Response.WaitAsync(TimeSpan.FromSeconds(5));
        if (accept) AssertName(result, template, "Keyboard name");
        else Assert.Null(result);
        Assert.False(h.Dialog.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task NamePromptsCancelAndWindowCloseReturnNull(bool template, bool cancelButton)
    {
        using var h = new PromptHarness(template, validate: _ => throw new InvalidOperationException("Cancellation must not validate."));
        if (cancelButton) h.Click(h.Cancel);
        else h.Dialog.Close();
        Assert.Null(await h.Response.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(h.Dialog.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task TemplateNamePromptConstrainsTemporaryChoice(bool allow, bool initial, bool edited)
    {
        using var h = new PromptHarness(true, allow, initial);
        var temporary = Assert.Single(h.Panel.Children.OfType<CheckBox>());
        Assert.Equal(allow, temporary.IsVisible);
        Assert.Equal(allow && initial, temporary.IsChecked);
        Assert.Equal(allow ? 260 : 190, h.Dialog.Height);
        var help = Assert.Single(h.Panel.Children.OfType<TextBlock>().Where(text => text.Opacity == 0.72));
        Assert.Equal(allow, help.IsVisible);
        temporary.IsChecked = edited;
        h.Input.Text = "  Temporary name  ";
        h.Click(h.Ok);
        var result = Assert.IsType<KastnDialogs.TemplateProjectPromptResult>(await h.Response.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("Temporary name", result.Name);
        Assert.Equal(allow && edited, result.Temporary);
    }

    private static void AssertName(object? result, bool template, string expected)
    {
        if (template)
        {
            var choice = Assert.IsType<KastnDialogs.TemplateProjectPromptResult>(result);
            Assert.Equal(expected, choice.Name);
            Assert.False(choice.Temporary);
        }
        else Assert.Equal(expected, Assert.IsType<string>(result));
    }

    private sealed class PromptHarness : IDisposable
    {
        public Window Owner { get; } = new() { Width = 600, Height = 400 };
        public Window Dialog { get; }
        public StackPanel Panel { get; }
        public TextBox Input { get; }
        public TextBlock Validation { get; }
        public Button Ok { get; }
        public Button Cancel { get; }
        public Task<object?> Response { get; }

        public PromptHarness(bool template, bool allowTemporary = false, bool initialTemporary = false,
            Func<string, string?>? validate = null)
        {
            Owner.Show();
            Response = OpenAsync();
            Dialog = Assert.Single(Owner.OwnedWindows);
            Dialog.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Panel = Assert.IsType<StackPanel>(Dialog.Content);
            Input = Assert.Single(Panel.Children.OfType<TextBox>());
            Validation = Assert.Single(Panel.Children.OfType<TextBlock>().Where(text => Equals(text.Foreground, Brushes.OrangeRed)));
            var buttons = Assert.Single(Panel.Children.OfType<StackPanel>()).Children.OfType<Button>().ToArray();
            Ok = Assert.Single(buttons.Where(button => Equals(button.Content, "OK")));
            Cancel = Assert.Single(buttons.Where(button => Equals(button.Content, "Cancel")));

            async Task<object?> OpenAsync()
            {
                if (template) return await KastnDialogs.PromptTemplateProjectAsync(
                    Owner, "Name prompt", "Original name", allowTemporary, initialTemporary, validate);
                return await KastnDialogs.PromptAsync(Owner, "Name prompt", "Name label", "Original name", validate);
            }
        }

        public void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Owner.OwnedWindows.ToArray()) dialog.Close();
            Owner.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
