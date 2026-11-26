using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Iris.Editor;

/// <summary>
/// The guided tour shown on first launch: one card per area of the window, the rest of the window dimmed. The
/// highlighted area stays usable. Skip or finish it once and it is not shown again; the toolbar button replays it.
/// </summary>
internal sealed partial class MainWindow
{
    private const double TutorialCardWidth = 380;
    private const double TutorialGap = 16;

    private readonly (string Title, string Text, Control Target)[] _tutorialSteps;
    private readonly Panel _tutorial = new() { IsVisible = false };
    private readonly Avalonia.Controls.Shapes.Path _tutorialShade = new() { Fill = Brush("#A0000000"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _tutorialFrame = new() { BorderBrush = AccentBrush, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _tutorialCard = new() { Width = TutorialCardWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly TextBlock _tutorialCount = new() { Foreground = MutedBrush, FontSize = 12 };
    private readonly TextBlock _tutorialTitle = new() { FontSize = 17, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _tutorialText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _tutorialBack = new() { Content = Strings.TutorialBack };
    private readonly Button _tutorialNext = new() { Classes = { "accent" } };
    private Control _exportButton = null!;
    private Control _helpButton = null!;
    private int _tutorialStep;

    private Control BuildTutorial()
    {
        Button skip = new() { Content = Strings.TutorialSkip };
        skip.Click += (_, _) => CloseTutorial();
        _tutorialBack.Click += (_, _) => ShowTutorial(_tutorialStep - 1);
        _tutorialNext.Click += (_, _) => NextTutorialStep();

        DockPanel buttons = new() { LastChildFill = false };
        DockPanel.SetDock(skip, Dock.Left);
        DockPanel.SetDock(_tutorialNext, Dock.Right);
        DockPanel.SetDock(_tutorialBack, Dock.Right);
        _tutorialBack.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(skip);
        buttons.Children.Add(_tutorialNext);
        buttons.Children.Add(_tutorialBack);

        _tutorialCard.Background = Brush("#262B31");
        _tutorialCard.BorderBrush = AccentBrush;
        _tutorialCard.BorderThickness = new Thickness(0, 3, 0, 0);
        _tutorialCard.CornerRadius = new CornerRadius(6);
        _tutorialCard.Padding = new Thickness(18, 14);
        _tutorialCard.BoxShadow = BoxShadows.Parse("0 6 24 0 #80000000");
        _tutorialCard.Child = new StackPanel
        {
            Spacing = 8,
            Children = { _tutorialCount, _tutorialTitle, _tutorialText, new Border { Height = 4 }, buttons },
        };

        _tutorial.Children.Add(_tutorialShade);
        _tutorial.Children.Add(_tutorialFrame);
        _tutorial.Children.Add(_tutorialCard);

        Opened += (_, _) =>
        {
            if (!L.TutorialSeen)
                ShowTutorial(_tutorialStep);
        };

        SizeChanged += (_, _) => PlaceTutorial();
        return _tutorial;
    }

    private void ShowTutorial(int step)
    {
        _tutorialStep = Math.Clamp(step, 0, _tutorialSteps.Length - 1);
        (string title, string text, _) = _tutorialSteps[_tutorialStep];
        bool last = _tutorialStep == _tutorialSteps.Length - 1;

        _tutorialCount.Text = $"{_tutorialStep + 1} / {_tutorialSteps.Length}";
        _tutorialTitle.Text = title;
        _tutorialText.Text = text;
        _tutorialBack.IsEnabled = _tutorialStep > 0;
        _tutorialNext.Content = last ? Strings.TutorialDone : Strings.TutorialNext;
        _welcome.IsVisible = false;
        _tutorial.IsVisible = true;
        PlaceTutorial();
        _tutorialNext.Focus();
    }

    private void NextTutorialStep()
    {
        if (_tutorialStep == _tutorialSteps.Length - 1)
            CloseTutorial();
        else
            ShowTutorial(_tutorialStep + 1);
    }

    private void CloseTutorial()
    {
        _tutorial.IsVisible = false;
        _tutorialStep = 0;

        if (L.TutorialSeen)
            return;

        L.TutorialSeen = true;
        L.Save();
    }

    // Escape skips, Enter and the arrows walk through the steps. Other keys keep working on the window.
    private bool TutorialKey(Key key)
    {
        switch (key)
        {
            case Key.Escape:
                CloseTutorial();
                return true;
            case Key.Enter or Key.Right:
                NextTutorialStep();
                return true;
            case Key.Left when _tutorialStep > 0:
                ShowTutorial(_tutorialStep - 1);
                return true;
            default:
                return false;
        }
    }

    // Dims the window except the step's area, then puts the card below a short area, or beside a tall one.
    private void PlaceTutorial()
    {
        if (!_tutorial.IsVisible)
            return;

        Control target = _tutorialSteps[_tutorialStep].Target;
        Size window = ClientSize;
        Point origin = target.TranslatePoint(default, this) ?? default;
        Rect hole = new Rect(origin, target.Bounds.Size).Inflate(4);

        _tutorialShade.Data = new GeometryGroup
        {
            FillRule = FillRule.EvenOdd,
            Children = { new RectangleGeometry(new Rect(window)), new RectangleGeometry(hole) },
        };

        _tutorialFrame.Margin = new Thickness(hole.X, hole.Y, 0, 0);
        _tutorialFrame.Width = hole.Width;
        _tutorialFrame.Height = hole.Height;

        _tutorialCard.Measure(Size.Infinity);
        double height = _tutorialCard.DesiredSize.Height;
        double x;
        double y;

        if (hole.Height < window.Height / 3)
        {
            x = hole.Center.X - TutorialCardWidth / 2;
            y = hole.Bottom + TutorialGap;
        }
        else if (window.Width - hole.Right >= TutorialCardWidth + 2 * TutorialGap)
        {
            x = hole.Right + TutorialGap;
            y = hole.Top + TutorialGap;
        }
        else if (hole.Left >= TutorialCardWidth + 2 * TutorialGap)
        {
            x = hole.Left - TutorialCardWidth - TutorialGap;
            y = hole.Top + TutorialGap;
        }
        else
        {
            x = hole.Center.X - TutorialCardWidth / 2;
            y = hole.Bottom - height - 2 * TutorialGap;
        }

        x = Math.Clamp(x, TutorialGap, Math.Max(TutorialGap, window.Width - TutorialCardWidth - TutorialGap));
        y = Math.Clamp(y, TutorialGap, Math.Max(TutorialGap, window.Height - height - TutorialGap));
        _tutorialCard.Margin = new Thickness(x, y, 0, 0);
    }
}
