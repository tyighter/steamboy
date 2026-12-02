using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FakeSteam.Windows;

namespace FakeSteam.Presentation;

public partial class WallpaperEnginePicker
{
    private readonly List<(string Key, Func<object> Value, Control Control)> propertyEditors = [];
    private bool optionsFocused;
    private int optionIndex;
    private readonly List<Border> optionRows = [];
    private readonly List<string> optionConditions=[];
    private WallpaperColorPicker? colorPicker;

    private void LoadWallpaperOptions()
    {
        propertyEditors.Clear();
        optionRows.Clear();
        optionConditions.Clear();
        WallpaperOptions.Children.Clear();
        optionsFocused = false;
        CloseColorPicker();
        WallpaperOptionsPanel.Visibility = Visibility.Collapsed;
        if (Wallpapers.SelectedItem is not Tile tile) return;
        try
        {
            var saved=ReadWallpaperOptions(tile.Wallpaper.Project);
            using var document = JsonDocument.Parse(File.ReadAllText(tile.Wallpaper.Project));
            if (!document.RootElement.TryGetProperty("general", out var general) ||
                !general.TryGetProperty("properties", out var properties)) return;
            foreach (var property in properties.EnumerateObject().OrderBy(p=>
                p.Value.TryGetProperty("order",out var order)&&order.ValueKind==JsonValueKind.Number&&order.TryGetDouble(out var n)?n:
                p.Value.TryGetProperty("index",out var index)&&index.ValueKind==JsonValueKind.Number&&index.TryGetDouble(out n)?n:0))
            {
                var spec = property.Value;
                if (!spec.TryGetProperty("type", out var type) || !spec.TryGetProperty("value", out var value)) continue;
                if(saved.TryGetValue(property.Name,out var previous))value=previous;
                var label = spec.TryGetProperty("text", out var text) ? text.ToString() : property.Name;
                label=System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(label,"<[^>]*>"," ")).Trim();
                if(label.Length>21&&label.StartsWith("ui_browse_properties_",StringComparison.Ordinal)){
                    label=label[21..].Replace('_',' ');label=char.ToUpperInvariant(label[0])+label[1..];
                }
                var row = new StackPanel { Margin = new Thickness(3, 6, 3, 6) };
                Control editor;
                Func<object> read;
                switch (type.GetString())
                {
                    case "bool":
                        var live = System.Text.RegularExpressions.Regex.IsMatch(property.Name + " " + label,
                            "clock|weather|calendar|date|system.*(info|stat)|cpu|memory|live.*(info|data)",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        var check = new CheckBox { Content = label, IsChecked = (!live||saved.ContainsKey(property.Name)) && value.ValueKind == JsonValueKind.True,
                            Foreground = System.Windows.Media.Brushes.White, MinHeight=36, VerticalContentAlignment=VerticalAlignment.Center };
                        row.Children.Add(new TextBlock{Text=label,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),FontSize=21});
                        void UpdateToggleLabel()=>check.Content=check.IsChecked==true ? "On" : "Off";
                        check.Checked+=(_,_)=>UpdateToggleLabel();check.Unchecked+=(_,_)=>UpdateToggleLabel();UpdateToggleLabel();
                        check.SetResourceReference(StyleProperty,"WallpaperOptionToggle");
                        editor = check; read = () => check.IsChecked == true;
                        break;
                    case "slider":
                        row.Children.Add(new TextBlock { Text = label, TextWrapping=TextWrapping.Wrap,FontSize=21,Margin=new Thickness(0,0,0,8) });
                        var slider = new Slider { Minimum = spec.TryGetProperty("min", out var min) ? min.GetDouble() : 0,
                            Maximum = spec.TryGetProperty("max", out var max) ? max.GetDouble() : 100,
                            Value = value.GetDouble(), SmallChange = spec.TryGetProperty("step", out var step) ? step.GetDouble() : 1 };
                        slider.SetResourceReference(StyleProperty,"WallpaperColorSlider");slider.Background=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(112,157,184));slider.Height=30;
                        editor = slider; read = () => slider.Value;
                        break;
                    case "combo":
                        row.Children.Add(new TextBlock { Text = label,TextWrapping=TextWrapping.Wrap,FontSize=21,Margin=new Thickness(0,0,0,8) });
                        var combo = new ComboBox { MinHeight=40, Padding=new Thickness(10,6,10,6) };
                        combo.SetResourceReference(StyleProperty,"WallpaperOptionChoice");
                        combo.PreviewMouseLeftButtonDown+=(_,e)=>{if(combo.Items.Count>0)combo.SelectedIndex=(combo.SelectedIndex+1)%combo.Items.Count;e.Handled=true;};
                        if (!spec.TryGetProperty("options", out var options)) continue;
                        foreach (var option in options.EnumerateArray())
                        {
                            var item = new ComboBoxItem { Content = option.GetProperty("label").ToString(),
                                Tag = option.GetProperty("value").Clone() };
                            combo.Items.Add(item);
                            if (item.Tag.ToString() == value.ToString()) combo.SelectedItem = item;
                        }
                        if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
                        editor = combo; read = () => ((ComboBoxItem)combo.SelectedItem).Tag;
                        break;
                    case "color":
                        row.Children.Add(new TextBlock { Text = label, FontSize=21,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8) });
                        var color=new WallpaperColorButton(value.ToString());
                        color.Click+=(_,_)=>OpenColorPicker(color,label);
                        editor=color;read=()=>color.SerializedValue;
                        break;
                    case "textinput":
                        row.Children.Add(new TextBlock { Text = label, FontSize=21,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8) });
                        var field = new TextBox { Text = value.ToString() };
                        editor = field; read = () => field.Text;
                        break;
                    default: continue;
                }
                row.Children.Add(editor);
                editor.FontSize = 20;
                System.Windows.Automation.AutomationProperties.SetName(editor,label);
                var outline = new Border { Child = row, BorderThickness = new Thickness(3), Padding = new Thickness(12,8,12,8),
                    Margin = new Thickness(0,5,0,5), CornerRadius=new CornerRadius(8), Background=new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(29,43,55)), BorderBrush = System.Windows.Media.Brushes.Transparent };
                optionRows.Add(outline);
                if (editor is Slider numeric)
                {
                    var number = new TextBlock { FontSize = 18, HorizontalAlignment = HorizontalAlignment.Right };
                    number.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Value") { Source = numeric, StringFormat = "{0:0.##}" });
                    row.Children.Add(number);
                }
                outline.PreviewMouseDown += (_, _) => {
                    optionIndex = optionRows.IndexOf(outline);
                    UpdateOptionFocus();
                };
                WallpaperOptions.Children.Add(outline);
                propertyEditors.Add((property.Name, read, editor));
                optionConditions.Add(spec.TryGetProperty("condition",out var condition)?condition.ToString():"");
                if(editor is CheckBox toggle){toggle.Checked+=(_,_)=>UpdateOptionConditions();toggle.Unchecked+=(_,_)=>UpdateOptionConditions();}
                if(editor is Slider range)range.ValueChanged+=(_,_)=>UpdateOptionConditions();
                if(editor is ComboBox choice)choice.SelectionChanged+=(_,_)=>UpdateOptionConditions();
            }
            UpdateOptionConditions();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { log.Write($"Could not read wallpaper options: {ex.Message}"); }
    }

    private Dictionary<string, object> WallpaperPropertyValues() =>
        propertyEditors.ToDictionary(editor => editor.Key, editor => editor.Value());

    private void WallpaperOptionsClicked(object sender, RoutedEventArgs e)
    {
        if (optionsFocused) NavigateWallpaperOptions(PadAction.Exit);
        else ShowWallpaperOptions();
    }

    private void ShowWallpaperOptions()
    {
        if (importing) return;
        if (propertyEditors.Count == 0) { Message.Text = "This wallpaper has no editable options."; return; }
        optionsFocused = true;
        optionIndex = optionRows.FindIndex(r=>r.Visibility==Visibility.Visible);
        if(optionIndex<0){optionsFocused=false;Message.Text="No options are available for the current wallpaper mode.";return;}
        WallpaperOptionsPanel.Visibility = Visibility.Visible;
        ImportButton.Content = "Adjust";
        DurationButton.IsEnabled = FilterButton.IsEnabled = false;
        UpdateOptionFocus();
    }

    private void NavigateWallpaperOptions(PadAction action)
    {
        if(colorPicker is not null){colorPicker.Navigate(action);return;}
        if (action is PadAction.Exit or PadAction.Details)
        {
            optionsFocused = false;
            WallpaperOptionsPanel.Visibility = Visibility.Collapsed;
            DurationButton.IsEnabled = FilterButton.IsEnabled = true;
            UpdateSelection();
            Wallpapers.Focus();
            return;
        }
        if (action is PadAction.Up or PadAction.Down)
        {
            var step=action==PadAction.Down ? 1 : -1;
            for(var next=optionIndex+step;next>=0&&next<propertyEditors.Count;next+=step)
                if(optionRows[next].Visibility==Visibility.Visible){optionIndex=next;break;}
        }
        var control = propertyEditors[optionIndex].Control;
        if (action is PadAction.Play or PadAction.Next or PadAction.Previous)
        {
            var step = action == PadAction.Previous ? -1 : 1;
            if (control is CheckBox check) check.IsChecked = action == PadAction.Play ? check.IsChecked != true : step > 0;
            else if (control is Slider slider) slider.Value = Math.Clamp(slider.Value + step * slider.SmallChange, slider.Minimum, slider.Maximum);
            else if (control is ComboBox combo) combo.SelectedIndex = Math.Clamp(combo.SelectedIndex + step, 0, combo.Items.Count - 1);
            else if (control is WallpaperColorButton color && action==PadAction.Play)
                OpenColorPicker(color,System.Windows.Automation.AutomationProperties.GetName(color));
        }
        UpdateOptionFocus();
    }

    private void UpdateOptionFocus()
    {
        for (var i = 0; i < optionRows.Count; i++)
            optionRows[i].BorderBrush = i == optionIndex ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Transparent;
        propertyEditors[optionIndex].Control.Focus();
        optionRows[optionIndex].BringIntoView();
    }
    private void OpenColorPicker(WallpaperColorButton button,string label)
    {
        if(importing)return;
        colorPicker=new WallpaperColorPicker(button.Value,label){Width=Math.Min(760,Math.Max(300,ActualWidth-80)),MaxHeight=Math.Max(220,ActualHeight-80)};
        colorPicker.Applied+=value=>{button.SetColor(value);SelectCustomBackgroundMode(button);CloseColorPicker();UpdateOptionConditions();UpdateOptionFocus();};
        colorPicker.Cancelled+=()=>{CloseColorPicker();UpdateOptionFocus();};
        ColorPickerHost.Children.Clear();ColorPickerHost.Children.Add(colorPicker);ColorPickerHost.Visibility=Visibility.Visible;colorPicker.Focus();
    }
    private void CloseColorPicker(){colorPicker=null;ColorPickerHost.Children.Clear();ColorPickerHost.Visibility=Visibility.Collapsed;}
    private void SelectCustomBackgroundMode(WallpaperColorButton button)
    {
        if(!propertyEditors.Any(e=>e.Key.Equals("schemecolor",StringComparison.OrdinalIgnoreCase)&&ReferenceEquals(e.Control,button)))return;
        var background=propertyEditors.FirstOrDefault(e=>e.Key.Equals("background",StringComparison.OrdinalIgnoreCase)).Control as ComboBox;
        if(background is null)return;
        var custom=background.Items.OfType<ComboBoxItem>().FirstOrDefault(item=>
            System.Text.RegularExpressions.Regex.IsMatch(item.Content?.ToString()??"","^(scheme colo[u]?r|custom colo[u]?r|ui_browse_properties_scheme_color)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        if(custom is not null)background.SelectedItem=custom;
    }
    private void UpdateOptionConditions(){
        var values=WallpaperPropertyValues();
        for(var i=0;i<optionConditions.Count;i++)optionRows[i].Visibility=WallpaperOptionCondition.Visible(optionConditions[i],values)?Visibility.Visible:Visibility.Collapsed;
        if(optionIndex<0||optionIndex>=optionRows.Count||optionRows[optionIndex].Visibility!=Visibility.Visible)
            optionIndex=Math.Max(0,optionRows.FindIndex(r=>r.Visibility==Visibility.Visible));
    }
    private string WallpaperOptionsPath(string project)=>Path.Combine(optionsDirectory,
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(project).ToUpperInvariant())))[..20]+".json");
    private Dictionary<string,JsonElement> ReadWallpaperOptions(string project){
        try{var path=WallpaperOptionsPath(project);return File.Exists(path)?JsonSerializer.Deserialize<Dictionary<string,JsonElement>>(File.ReadAllText(path))??[]:[];}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){log.Write($"Could not read wallpaper options: {ex.Message}");return [];}
    }
    private void SaveWallpaperOptions(string project){
        try{Directory.CreateDirectory(optionsDirectory);var path=WallpaperOptionsPath(project);File.WriteAllText(path+".pending",JsonSerializer.Serialize(WallpaperPropertyValues()));File.Move(path+".pending",path,true);}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){log.Write($"Could not save wallpaper options: {ex.Message}");}
    }
}
