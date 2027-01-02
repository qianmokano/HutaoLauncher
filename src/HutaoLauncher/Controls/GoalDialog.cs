using HutaoLauncher.Core.Cultivation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace HutaoLauncher.Controls;

/// <summary>设定一个角色的养成目标。</summary>
public static class GoalDialog
{
    private const int DefaultLevel = 90;
    private const int DefaultSkill = 9;

    /// <param name="plan">现有的目标，没有时使用默认值。</param>
    /// <returns>用户取消时返回 null。</returns>
    public static async Task<CultivationPlan?> ShowAsync(XamlRoot? root, CultivationAvatar avatar, CultivationPlan? plan)
    {
        if (root is null)
            return null;
        var panel = new Grid { ColumnSpacing = 12, RowSpacing = 4, MinWidth = 380 };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(68) });

        var level = AddRow(panel, "角色等级", avatar.Level, avatar.MaxLevel, plan?.Level ?? DefaultLevel);
        var skills = new List<Func<int>>();
        foreach (var (skill, label, target) in avatar.Skills.Zip(["普通攻击", "元素战技", "元素爆发"], plan?.Skills ?? [DefaultSkill, DefaultSkill, DefaultSkill]))
            skills.Add(AddRow(panel, label, skill.Level, skill.MaxLevel, target));
        // 换过武器时，原来的目标不再适用
        var weapon = avatar.Weapon is not { } x ? null
            : AddRow(panel, x.Name, x.Level, x.MaxLevel, plan is null || plan.IsWeaponChanged(avatar) ? DefaultLevel : plan.WeaponId == 0 ? x.Level : plan.WeaponLevel);
        var note = new TextBlock
        {
            Margin = new Thickness(0, 8, 0, 0),
            Style = (Style)Application.Current.Resources["TileLabelStyle"],
            Text = "天赋等级不含命座的加成。" + (avatar.Weapon is { IsPromoteUnknown: true } ? "武器如果已经突破，会多算一次突破材料。" : ""),
        };
        AddTo(panel, note, panel.RowDefinitions.Count, 0);
        Grid.SetColumnSpan(note, 3);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = App.Window.Theme,
            Title = $"{avatar.Name}的养成目标",
            Content = new ScrollViewer { Content = panel },
            PrimaryButtonText = plan is null ? "加入养成" : "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowInTurnAsync() != ContentDialogResult.Primary)
            return null;

        int SkillAt(int index) => index < skills.Count ? skills[index]() : 1;
        // 武器已经达到目标时不记录，之后换武器也不用提示
        var hasWeapon = weapon is not null && weapon() > avatar.Weapon!.Level;
        return new CultivationPlan(avatar.Id, level(), SkillAt(0), SkillAt(1), SkillAt(2), hasWeapon ? avatar.Weapon!.Id : 0, hasWeapon ? weapon!() : 0, plan?.Enabled ?? true);
    }

    /// <returns>读取选择的目标等级。</returns>
    private static Func<int> AddRow(Grid panel, string label, int current, int max, int target)
    {
        var row = panel.RowDefinitions.Count;
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTipService.SetToolTip(name, label);
        AddTo(panel, name, row, 0);
        var value = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        AddTo(panel, value, row, 2);
        if (current >= max)
        {
            value.Text = $"{current}";
            AddTo(panel, new TextBlock { Text = "已达到上限", VerticalAlignment = VerticalAlignment.Center, Style = (Style)Application.Current.Resources["TileLabelStyle"] }, row, 1);
            return () => current;
        }
        var slider = new Slider { Minimum = current, Maximum = max, Value = Math.Clamp(target, current, max), StepFrequency = 1, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, label);
        void Update() => value.Text = (int)slider.Value > current ? $"{current} → {(int)slider.Value}" : $"{current}";
        slider.ValueChanged += (_, _) => Update();
        Update();
        AddTo(panel, slider, row, 1);
        return () => (int)slider.Value;
    }

    private static void AddTo(Grid panel, FrameworkElement element, int row, int column)
    {
        while (panel.RowDefinitions.Count <= row)
            panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        panel.Children.Add(element);
    }
}
