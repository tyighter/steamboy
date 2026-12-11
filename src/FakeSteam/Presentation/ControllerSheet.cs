using System.Windows;

using System.Windows.Controls;

using System.Windows.Input;

using System.Windows.Media;

using System.Windows.Threading;

using FakeSteam.Windows;

namespace FakeSteam.Presentation;

internal sealed class ControllerSheet:Window

{

    internal readonly Dictionary<string,Button> PromptButtons=[];
    internal readonly TextBox Query=new(){FontSize=24,Padding=new Thickness(10),Margin=new Thickness(0,8,0,8)};

    internal readonly ListBox Rows=new(){FontSize=22,BorderThickness=new Thickness(0),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Stretch};

    internal readonly TextBlock Heading=new(){FontSize=30},Status=new(){FontSize=16,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)};

    private readonly System.Windows.Controls.Primitives.UniformGrid keys = new() { Columns = OnScreenKeys.Columns, Visibility = Visibility.Collapsed };
    private readonly List<Button?> keyButtons = [];
    private readonly string[] keyNames;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Gamepad pad = new();
    private Action? flushQuery;

    private readonly bool argumentKeyboard;
    private bool upperCase;
    private string? argumentKeyboardStatus;
    private int keyIndex = OnScreenKeys.Columns;
    private bool keyboard;
    private long lastMouse;
    private bool controllerArmed;private long inputReadyAt;
    private bool AcceptControllerFrame(){
        if(controllerArmed)return true;
        if(Environment.TickCount64<inputReadyAt||pad.Snapshots.Count==0)return false;
        if(pad.Snapshots.Any(s=>ControllerProfiles.Map(s)!=0||Math.Abs((int)s.X)>ControllerProfiles.Threshold(s.Id)||Math.Abs((int)s.Y)>ControllerProfiles.Threshold(s.Id)))return false;
        controllerArmed=true;pad.Reset();return false;
    }

    internal readonly CancellationTokenSource Lifetime=new();

    internal event Action<int>? Chosen;internal event Action<PadAction>? Command;
    internal Func<PadAction, bool>? HandleNavigation { get; set; }
    internal bool ChooseOnDoubleClick { get; set; } = true;

    internal readonly Image Preview=new(){Height=210,Stretch=Stretch.Uniform,Visibility=Visibility.Collapsed,Margin=new Thickness(0,8,0,10)};
    internal bool Working;
    internal readonly Border PreviewHost=new();
    private readonly ProgressBar activityProgress = new()
    {
        IsIndeterminate = true, Height = 4, Margin = new Thickness(0, 7, 0, 0), Visibility = Visibility.Collapsed
    };
    internal void ShowActivity(bool active) => activityProgress.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
    internal void SetPreview(FrameworkElement content,double height=300){PreviewHost.Child=content;PreviewHost.Height=height;}
    internal void SetSidePreview(FrameworkElement content, FrameworkElement? header = null, double minimumControlsWidth = 0)
    {
        var body = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = minimumControlsWidth });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });

        var layout = (Grid)Rows.Parent;
        layout.Children.Remove(Rows);
        layout.Children.Remove(PreviewHost);
        if (header is not null)
        {
            Grid.SetRow(header, 2);
            layout.Children.Add(header);
        }
        Grid.SetRow(Rows, 0);
        Rows.Margin = new Thickness(0, 0, 16, 0);
        body.Children.Add(Rows);

        PreviewHost.Child = content;
        PreviewHost.Height = double.NaN;
        Grid.SetRow(PreviewHost, 0);
        Grid.SetColumn(PreviewHost, 1);
        body.Children.Add(PreviewHost);

        Grid.SetRow(body, 3);
        layout.Children.Add(body);
    }
    internal bool WrapNavigation {get;set;}
    private bool captureInput;private Border? capturePrompts;
    internal bool CaptureInput {get=>captureInput;set{captureInput=value;if(capturePrompts is not null)capturePrompts.Visibility=value?Visibility.Collapsed:Visibility.Visible;}}
    internal IReadOnlyList<ControllerSnapshot> ControllerStates=>pad.Snapshots;
    internal event Action? InputFrame;

    private readonly Brush ink,line;
    internal DialogPalette Palette { get; }
    internal int ThemeIndex { get; }
    internal bool ThemedButtons => ThemeIndex is 0 or 2;
    internal Brush ActionFill => ThemeIndex switch { 0 => StandardControls.Secondary, 2 => StandardControls.XmbSecondary, _ => Palette.Tile };
    internal Brush PrimaryActionFill => ThemeIndex switch { 0 => StandardControls.Primary, 2 => StandardControls.XmbPrimary, _ => Palette.Selection };

    internal ControllerSheet(Window owner, string title, int theme, bool search = false)
        : this(owner, title, theme, search, false) { }

    internal ControllerSheet(Window owner, string title, int theme, bool search, bool argumentKeyboard)
    {
        this.argumentKeyboard = argumentKeyboard;
        ThemeIndex = theme;

        Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/SteamBoy;component/Presentation/ControllerPrompts.xaml",UriKind.Relative)});
        StandardControls.ApplyPalette(Resources, theme);
        if (ThemedButtons) Resources[typeof(Button)] = theme == 2 ? StandardControls.XmbButton : StandardControls.Button;

        Owner=owner;Title=title;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.CenterOwner;Topmost=true;Width=Math.Max(400,Math.Min(1040,owner.ActualWidth-48));Height=Math.Max(280,Math.Min(820,owner.ActualHeight-48));ShowInTaskbar=false;

        FontFamily=new FontFamily(theme==1?"Consolas":"Segoe UI");if(theme==1){TextOptions.SetTextRenderingMode(this,TextRenderingMode.Aliased);TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);}

        Palette = DialogPalette.For(theme);
        Palette.Apply(Resources);
        ink = Palette.Ink;
        line = Palette.Line;
        Background = Palette.Surface;
        Foreground = ink;
        Query.Background = Palette.Tile;
        Query.Foreground = ink;
        Query.BorderBrush = line;
        Query.CaretBrush = ink;

        var frame=new Border{Padding=new Thickness(24),BorderThickness=new Thickness(2),BorderBrush=line,CornerRadius=new CornerRadius(theme==1?4:14)};Content=frame;

        var grid=new Grid();frame.Child=grid;for(var i=0;i<7;i++)grid.RowDefinitions.Add(new(){Height=i==3?new GridLength(1,GridUnitType.Star):GridLength.Auto});

        Heading.Text=title;Heading.Foreground=Status.Foreground=ink;grid.Children.Add(Heading);Query.Visibility=search?Visibility.Visible:Visibility.Collapsed;Grid.SetRow(Query,1);grid.Children.Add(Query);Rows.Foreground=ink;PreviewHost.Child=Preview;Grid.SetRow(PreviewHost,2);grid.Children.Add(PreviewHost);Grid.SetRow(Rows,3);grid.Children.Add(Rows);Grid.SetRow(keys,4);grid.Children.Add(keys);
        var statusPanel = new StackPanel { Children = { Status, activityProgress } };
        Grid.SetRow(statusPanel, 5);
        grid.Children.Add(statusPanel);

        var rowRadius = theme switch { 0 => StandardControls.Radius, 2 => StandardControls.XmbRadius, 1 => new CornerRadius(2), _ => new CornerRadius(6) };
        var style=new Style(typeof(ListBoxItem));style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(12,9,12,9)));style.Setters.Add(new Setter(Control.BorderThicknessProperty,new Thickness(2)));style.Setters.Add(new Setter(Control.BorderBrushProperty,Brushes.Transparent));style.Setters.Add(new Setter(Control.ForegroundProperty,ink));var selected=new Trigger{Property=ListBoxItem.IsSelectedProperty,Value=true};selected.Setters.Add(new Setter(Control.BorderBrushProperty,ThemedButtons?Brushes.White:line));selected.Setters.Add(new Setter(Control.BackgroundProperty,PrimaryActionFill));style.Triggers.Add(selected);var surface=new FrameworkElementFactory(typeof(Border));surface.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));surface.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));surface.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));surface.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));surface.SetValue(Border.CornerRadiusProperty,rowRadius);var content=new FrameworkElementFactory(typeof(ContentPresenter));content.SetValue(FrameworkElement.HorizontalAlignmentProperty,HorizontalAlignment.Stretch);surface.AppendChild(content);style.Setters.Add(new Setter(Control.TemplateProperty,new ControlTemplate(typeof(ListBoxItem)){VisualTree=surface}));Rows.ItemContainerStyle=style;

        var itemText=new FrameworkElementFactory(typeof(TextBlock));itemText.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding());itemText.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);Rows.ItemTemplate=new DataTemplate{VisualTree=itemText};

        var prompts=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};var promptBacker=new Border{Child=prompts,Background=Palette.Inset,CornerRadius=new CornerRadius(6),Padding=new Thickness(4),Margin=new Thickness(0,8,0,0)};capturePrompts=promptBacker;Grid.SetRow(promptBacker,6);grid.Children.Add(promptBacker);

        foreach(var prompt in new[]{("A","Select",PadAction.Play),("B","Back",PadAction.Exit),("X","Keyboard",PadAction.X),("Y","Filter",PadAction.Steam),("LB","Previous",PadAction.AddTrailer),("RB","Next",PadAction.Details),("View","Favourite",PadAction.Settings),("Menu","Retry",PadAction.Search)}){

            var button=new Button{Content=prompt.Item2,Tag=prompt.Item1,Style=(Style)FindResource("XboxPrompt")};PromptButtons[prompt.Item1]=button;button.Click+=(_,_)=>Navigate(prompt.Item3);if(prompt.Item1 is "X" or "Y" or "View" or "Menu")button.SetBinding(VisibilityProperty,new System.Windows.Data.Binding("Visibility"){Source=Query});prompts.Children.Add(button);

        }

        var symbols = argumentKeyboard ? "-_/\\\"'=.:,;!?@#$%^&*()+[]{}<>|~`" : "";
        keyNames = [.. OnScreenKeys.Qwerty, .. symbols.Select(key => key.ToString()), "Shift", "Space", "Erase", "Clear", "Done"];
        foreach (var key in keyNames)
        {
            if (key.Length == 0)
            {
                keyButtons.Add(null);
                keys.Children.Add(new Border());
                continue;
            }
            var index = keyButtons.Count;
            var button = new Button { Content = key, FontSize = 18, Height = 36, Margin = new Thickness(2),
                Foreground = ink, Background = ThemedButtons ? ActionFill : Brushes.Transparent, BorderBrush = line, Focusable = false };
            if (ThemedButtons) button.Padding = new Thickness(4);
            button.Click += (_, _) => { FocusKey(index); PressKey(); };
            keyButtons.Add(button);
            keys.Children.Add(button);
        }

        PromptInput.Configure(this, button => (string?)button.Tag switch
        {
            "X" => "F3", "Y" => "Tab", "LB" => "PgUp", "RB" => "PgDn", "View" => "F2", "Menu" => "F5", _ => null
        });
        Activated += (_, _) => PromptInput.Sync(this);
        Rows.MouseDoubleClick += (_, _) => { if (ChooseOnDoubleClick) Choose(); };
        PreviewKeyDown+=(_,e)=>{

            PromptInput.Use(this, keyboard: true);
            if (Query.IsKeyboardFocusWithin &&
                !(keyboard && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Up or Key.Down or Key.Left or Key.Right) &&
                e.Key is not (Key.Enter or Key.Escape or Key.Tab or Key.F2 or Key.F3 or Key.F4 or Key.F5 or Key.PageUp or Key.PageDown)) return;

            if(e.IsRepeat&&(e.Key is (Key.Enter or Key.Escape)||theme==1&&e.Key==Key.Space)){e.Handled=true;return;}
            PadAction? action=e.Key switch{Key.Up=>PadAction.Up,Key.Down=>PadAction.Down,Key.Left=>PadAction.Previous,Key.Right=>PadAction.Next,Key.Space when theme==1=>PadAction.Play,Key.Enter=>PadAction.Play,Key.Escape=>PadAction.Exit,Key.PageUp=>PadAction.AddTrailer,Key.PageDown=>PadAction.Details,Key.F3=>PadAction.X,Key.Tab=>PadAction.Steam,Key.F2=>PadAction.Settings,Key.F4=>PadAction.Refresh,Key.F5=>PadAction.Search,_=>null};
            if(action is {} a){e.Handled=true;if(!pad.IsNavigationEcho(a, fromPad: false, e.IsRepeat))Navigate(a);}

        };

        Activated+=(_,_)=>{pad.Reset();controllerArmed=false;inputReadyAt=Environment.TickCount64+180;};
        MouseMove+=(_,_)=>{lastMouse=Environment.TickCount64;Cursor=Cursors.Arrow;ForceCursor=false;};
        timer.Tick += (_, _) =>
        {
            if (!IsActive) return;
            if (!ForceCursor && Environment.TickCount64 - lastMouse > 3000) PointerToolTips.HidePointer(this);
            var action = keyboard ? pad.PollKeyboard() : pad.Poll(deliberateNavigation: true);
            InputFrame?.Invoke();
            if (!CaptureInput && AcceptControllerFrame() && action is { } input && !pad.IsNavigationEcho(input, fromPad: true))
            {
                PromptInput.Use(this, keyboard: false);
                PointerToolTips.HidePointer(this);
                Navigate(input);
            }
        };
        Loaded+=(_,_)=>{pad.Reset();timer.Start();Rows.Focus();};Closed+=(_,_)=>{timer.Stop();pad.Dispose();Lifetime.Cancel();};

    }

    internal void SetRows(IEnumerable<string> rows){var index=Rows.SelectedIndex;Rows.ItemsSource=rows.ToArray();Rows.SelectedIndex=Math.Clamp(index,0,Math.Max(0,Rows.Items.Count-1));}

    internal void RefreshOnQueryChange(Action refresh)
    {
        var delay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(125) };
        flushQuery = () =>
        {
            if (!delay.IsEnabled) return;
            delay.Stop();
            refresh();
        };
        delay.Tick += (_, _) => flushQuery();
        Query.TextChanged += (_, _) => { delay.Stop(); delay.Start(); };
        Closed += (_, _) => delay.Stop();
    }

    private void Choose()
    {
        if (Working) return;
        flushQuery?.Invoke();
        if (Rows.SelectedIndex >= 0) Chosen?.Invoke(Rows.SelectedIndex);
    }

    private void Navigate(PadAction action){

        if(action==PadAction.Exit){if(keyboard){CloseKeyboard();}else if(HandleNavigation?.Invoke(action)!=true)Close();return;}

        if(Working){Command?.Invoke(action);return;}

        if (keyboard)
        {
            if (action == PadAction.Play) PressKey();
            else if (action == PadAction.X) CloseKeyboard();
            else if (argumentKeyboard && action is PadAction.AddTrailer or PadAction.Details)
                Query.CaretIndex = Math.Clamp(Query.CaretIndex + (action == PadAction.AddTrailer ? -1 : 1), 0, Query.Text.Length);
            else FocusKey(OnScreenKeys.Move(keyNames, keyIndex, action));
            return;
        }

        if (action == PadAction.X && Query.IsVisible)
        {
            OpenKeyboard();
            return;
        }

        if(HandleNavigation?.Invoke(action)==true)return;

        if(action is PadAction.Up or PadAction.Down){var count=Rows.Items.Count;if(count==0)return;var next=Rows.SelectedIndex<0?(action==PadAction.Down?0:count-1):Rows.SelectedIndex+(action==PadAction.Down?1:-1);Rows.SelectedIndex=WrapNavigation?(next+count)%count:Math.Clamp(next,0,count-1);if(Rows.SelectedItem is {} item)Rows.ScrollIntoView(item);}

        else if(action==PadAction.Play)Choose();else if(Command is null&&action is PadAction.AddTrailer or PadAction.Details){Rows.SelectedIndex=Math.Clamp(Rows.SelectedIndex+(action==PadAction.Details?10:-10),0,Math.Max(0,Rows.Items.Count-1));if(Rows.SelectedItem is {} item)Rows.ScrollIntoView(item);}else Command?.Invoke(action);

    }

    internal void OpenKeyboard()
    {
        if (keyboard) return;
        keyboard = true;
        keys.Visibility = Visibility.Visible;
        var caret = Query.IsKeyboardFocusWithin ? Query.CaretIndex : Query.Text.Length;
        Query.Focus();
        Query.CaretIndex = caret;
        if (argumentKeyboard)
        {
            argumentKeyboardStatus = Status.Text;
            Status.Text = "A Type   LB/RB Move cursor   B Finish typing";
        }
        FocusKey(keyIndex);
    }

    private void CloseKeyboard()
    {
        keyboard = false;
        keys.Visibility = Visibility.Collapsed;
        Rows.Focus();
        if (argumentKeyboard) Status.Text = argumentKeyboardStatus ?? "";
    }

    private void FocusKey(int index)
    {
        if (index != keyIndex) keyButtons[keyIndex]!.Background = ThemedButtons ? ActionFill : Brushes.Transparent;
        keyIndex = index;
        keyButtons[keyIndex]!.Background = PrimaryActionFill;
    }

    private void PressKey()
    {
        var value = keyNames[keyIndex];
        switch (value)
        {
            case "Done":
                CloseKeyboard();
                KeyboardAccepted?.Invoke();
                return;
            case "Shift":
                upperCase = !upperCase;
                for (var index = OnScreenKeys.Columns; index < OnScreenKeys.Qwerty.Length; index++)
                    if (keyButtons[index] is { } button)
                        button.Content = upperCase ? keyNames[index].ToUpperInvariant() : keyNames[index];
                break;
            case "Erase":
                if (Query.SelectionLength == 0 && Query.CaretIndex > 0) Query.Select(Query.CaretIndex - 1, 1);
                ReplaceSelection("");
                break;
            case "Clear":
                Query.Clear();
                break;
            default:
                ReplaceSelection(value == "Space" ? " " : upperCase ? value.ToUpperInvariant() : value);
                break;
        }
    }

    internal event Action? KeyboardAccepted;

    private void ReplaceSelection(string replacement)
    {
        var start = Query.SelectionStart;
        Query.SelectedText = replacement;
        Query.CaretIndex = start + replacement.Length;
    }
}
