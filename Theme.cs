using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace FocusDock;

// Shared dark styles: every clickable control gets the same hover and pressed feedback.
internal static class Theme
{
    private static ResourceDictionary? _resources;
    internal static ResourceDictionary Resources => _resources ??= (ResourceDictionary)XamlReader.Parse(Xaml);
    internal static ControlTemplate Button => (ControlTemplate)Resources["DockButton"];
    internal static ControlTemplate Composer => (ControlTemplate)Resources["DockInput"];
    internal static ControlTemplate Scroll => (ControlTemplate)Resources["DockScroll"];

    private const string Xaml = """
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
  <ControlTemplate x:Key="DockButton" TargetType="Button">
    <Grid x:Name="Root" RenderTransformOrigin="0.5,0.5">
      <Grid.RenderTransform><ScaleTransform x:Name="Press"/></Grid.RenderTransform>
      <Border CornerRadius="9" Background="{TemplateBinding Background}"/>
      <Border x:Name="Hover" CornerRadius="9" Background="#FFFFFF" Opacity="0"/>
      <Border x:Name="Ring" CornerRadius="9" BorderBrush="#8AB4FF" BorderThickness="1.5" Opacity="0"/>
      <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
    </Grid>
    <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True">
        <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="Opacity" To="0.085" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
        <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Hover" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
      </Trigger>
      <Trigger Property="IsPressed" Value="True">
        <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Press" Storyboard.TargetProperty="ScaleX" To="0.93" Duration="0:0:0.07"/><DoubleAnimation Storyboard.TargetName="Press" Storyboard.TargetProperty="ScaleY" To="0.93" Duration="0:0:0.07"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
        <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Press" Storyboard.TargetProperty="ScaleX" To="1" Duration="0:0:0.16"/><DoubleAnimation Storyboard.TargetName="Press" Storyboard.TargetProperty="ScaleY" To="1" Duration="0:0:0.16"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
      </Trigger>
      <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Ring" Property="Opacity" Value="1"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4"/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <ControlTemplate x:Key="DockInput" TargetType="TextBox">
    <Grid>
      <Border CornerRadius="10" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1"/>
      <Border x:Name="Over" CornerRadius="10" BorderBrush="#40FFFFFF" BorderThickness="1" Opacity="0"/>
      <Border x:Name="Ring" CornerRadius="10" BorderBrush="#8AB4FF" BorderThickness="1" Opacity="0"/>
      <ScrollViewer x:Name="PART_ContentHost" Margin="1" VerticalAlignment="Center" IsTabStop="False"/>
    </Grid>
    <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Over" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Over" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
            <Trigger Property="IsKeyboardFocusWithin" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Ring" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Ring" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.2"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <ControlTemplate x:Key="DockScroll" TargetType="ScrollViewer">
    <Grid>
      <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" CanContentScroll="{TemplateBinding CanContentScroll}"/>
      <ScrollBar x:Name="PART_VerticalScrollBar" HorizontalAlignment="Right" Margin="0,0,-8,0" Orientation="Vertical" Minimum="0"
                 Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}"
                 Value="{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}"
                 Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}"/>
    </Grid>
  </ControlTemplate>

  <Style TargetType="CheckBox">
    <Setter Property="Cursor" Value="Hand"/>
    <Setter Property="FocusVisualStyle" Value="{x:Null}"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="CheckBox">
          <Grid Background="#00FFFFFF">
            <Border x:Name="Ring" CornerRadius="8" Background="#1A8AB4FF" Opacity="0"/>
            <Grid x:Name="Row" Margin="6,3">
              <Grid.ColumnDefinitions><ColumnDefinition Width="Auto"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
              <Grid Width="17" Height="17" VerticalAlignment="Center">
                <Rectangle RadiusX="4" RadiusY="4" Stroke="#66758F" StrokeThickness="1.5" Fill="Transparent"/>
                <Rectangle x:Name="Over" RadiusX="4" RadiusY="4" Stroke="#8AB4FF" StrokeThickness="1.5" Opacity="0"/>
                <Path x:Name="Hint" Data="M4.5,8.8 L7.4,11.6 L12.6,5.9" Stroke="#8AB4FF" StrokeThickness="1.8" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round" Opacity="0"/>
                <Grid x:Name="On" Opacity="0" RenderTransformOrigin="0.5,0.5">
                  <Grid.RenderTransform><ScaleTransform x:Name="Pop" ScaleX="0.6" ScaleY="0.6"/></Grid.RenderTransform>
                  <Rectangle RadiusX="4" RadiusY="4" Fill="#8AB4FF"/>
                  <Path Data="M4.5,8.8 L7.4,11.6 L12.6,5.9" Stroke="#0F1520" StrokeThickness="1.8" StrokeStartLineCap="Round" StrokeEndLineCap="Round" StrokeLineJoin="Round"/>
                </Grid>
              </Grid>
              <ContentPresenter Grid.Column="1" Margin="10,0,0,0" VerticalAlignment="Center"/>
            </Grid>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsMouseOver" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Over" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.12"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Hint" Storyboard.TargetProperty="Opacity" To="0.45" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Over" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Hint" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Ring" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.12"/></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Ring" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.18"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
            <Trigger Property="IsChecked" Value="True">
              <Trigger.EnterActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="On" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.12"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Row" Storyboard.TargetProperty="Opacity" To="0.6" Duration="0:0:0.2"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Pop" Storyboard.TargetProperty="ScaleX" To="1" Duration="0:0:0.24"><DoubleAnimation.EasingFunction><BackEase EasingMode="EaseOut" Amplitude="0.6"/></DoubleAnimation.EasingFunction></DoubleAnimation><DoubleAnimation Storyboard.TargetName="Pop" Storyboard.TargetProperty="ScaleY" To="1" Duration="0:0:0.24"><DoubleAnimation.EasingFunction><BackEase EasingMode="EaseOut" Amplitude="0.6"/></DoubleAnimation.EasingFunction></DoubleAnimation></Storyboard></BeginStoryboard></Trigger.EnterActions>
              <Trigger.ExitActions><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="On" Storyboard.TargetProperty="Opacity" To="0" Duration="0:0:0.14"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Row" Storyboard.TargetProperty="Opacity" To="1" Duration="0:0:0.2"/></Storyboard></BeginStoryboard><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetName="Pop" Storyboard.TargetProperty="ScaleX" To="0.6" Duration="0:0:0.14"/><DoubleAnimation Storyboard.TargetName="Pop" Storyboard.TargetProperty="ScaleY" To="0.6" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></Trigger.ExitActions>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ScrollBar">
    <Setter Property="Width" Value="6"/>
    <Setter Property="MinWidth" Value="6"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ScrollBar">
          <Track x:Name="PART_Track" IsDirectionReversed="True">
            <Track.Thumb>
              <Thumb>
                <Thumb.Template>
                  <ControlTemplate TargetType="Thumb">
                    <Border x:Name="Bar" CornerRadius="3" Background="#33FFFFFF" Margin="1,0"/>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ToolTip">
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ToolTip">
          <Border CornerRadius="7" Background="#242D40" BorderBrush="#26FFFFFF" BorderThickness="1" Padding="9,5">
            <Border.Triggers><EventTrigger RoutedEvent="FrameworkElement.Loaded"><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty="Opacity" From="0" To="1" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></EventTrigger></Border.Triggers>
            <ContentPresenter TextElement.Foreground="#EEF2FA" TextElement.FontSize="11.5"/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="ContextMenu">
    <Setter Property="Foreground" Value="#EEF2FA"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="ContextMenu">
          <Border CornerRadius="11" Background="#19202F" BorderBrush="#26FFFFFF" BorderThickness="1" Padding="5"><Border.Triggers><EventTrigger RoutedEvent="FrameworkElement.Loaded"><BeginStoryboard><Storyboard><DoubleAnimation Storyboard.TargetProperty="Opacity" From="0" To="1" Duration="0:0:0.14"/></Storyboard></BeginStoryboard></EventTrigger></Border.Triggers><ItemsPresenter/></Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <Style TargetType="MenuItem">
    <Setter Property="Foreground" Value="#EEF2FA"/>
    <Setter Property="Template">
      <Setter.Value>
        <ControlTemplate TargetType="MenuItem">
          <Border x:Name="Row" CornerRadius="7" Background="Transparent" Padding="8,7" Cursor="Hand">
            <Grid>
              <Grid.ColumnDefinitions><ColumnDefinition Width="18"/><ColumnDefinition Width="*"/><ColumnDefinition Width="18"/></Grid.ColumnDefinitions>
              <TextBlock x:Name="Mark" Text="&#x2713;" Foreground="#8AB4FF" Visibility="Hidden"/>
              <ContentPresenter Grid.Column="1" ContentSource="Header"/>
              <TextBlock x:Name="More" Grid.Column="2" Text="&#x203A;" HorizontalAlignment="Right" Visibility="Hidden"/>
              <Popup x:Name="PART_Popup" Placement="Right" HorizontalOffset="10" VerticalOffset="-13" AllowsTransparency="True" PopupAnimation="Fade" IsOpen="{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}">
                <Border CornerRadius="11" Background="#19202F" BorderBrush="#26FFFFFF" BorderThickness="1" Padding="5" MinWidth="120"><ItemsPresenter/></Border>
              </Popup>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Row" Property="Background" Value="#17FFFFFF"/></Trigger>
            <Trigger Property="IsChecked" Value="True"><Setter TargetName="Mark" Property="Visibility" Value="Visible"/></Trigger>
            <Trigger Property="HasItems" Value="True"><Setter TargetName="More" Property="Visibility" Value="Visible"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>
""";
}
