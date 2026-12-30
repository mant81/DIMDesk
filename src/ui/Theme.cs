using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DIMDesk
{
	/// <summary>색과 공통 조작 요소. 화면은 여기 있는 것만 쓴다</summary>
	static class Theme
	{
		public static readonly Brush Window = Color("#F3F6FA");
		public static readonly Brush Band = Color("#EAF1F8");
		public static readonly Brush Panel = Color("#FFFFFF");
		public static readonly Brush Header = Color("#DDE9F6");
		public static readonly Brush Hover = Color("#E6EFF9");
		/// <summary>고른 줄과 눌린 단추</summary>
		public static readonly Brush Soft = Color("#CFE1F5");
		public static readonly Brush SoftLine = Color("#8DB8E8");
		public static readonly Brush Line = Color("#C6D4E4");
		public static readonly Brush Text = Color("#192A3C");
		public static readonly Brush Muted = Color("#5F7388");
		public static readonly Brush Accent = Color("#1468C6");
		public static readonly Brush Danger = Color("#C82832");
		public static readonly Brush Success = Color("#1E9E4A");
		public static readonly Brush Warning = Color("#B86E00");
		/// <summary>표의 배경색, 메모지, 바뀐 곳 표시에 쓰는 옅은 색</summary>
		public static readonly Brush Gray = Color("#EEF1F5"), Blue = Color("#DCEBFC"), Green = Color("#DDF4E3"), Yellow = Color("#FFF4C7"), Red = Color("#FDE3E3"), Peach = Color("#FFE2CF");

		public static readonly FontFamily Font = new FontFamily("Segoe UI, Malgun Gothic");
		public static readonly FontFamily Mono = new FontFamily("Consolas, Malgun Gothic");
		public static readonly FontFamily Icons = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

		public static Brush Color(string hex)
		{
			var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
			brush.Freeze();
			return brush;
		}

		/// <summary>프로그램 전체의 기본 모양을 정한다</summary>
		public static void Install(Application app)
		{
			app.Resources = (ResourceDictionary)XamlReader.Parse(Styles);
		}

		/// <summary>창의 글꼴과 바탕을 정한다</summary>
		public static void Prepare(System.Windows.Window window)
		{
			window.FontFamily = Font;
			window.FontSize = 13;
			window.Foreground = Text;
			window.Background = Panel;
			window.UseLayoutRounding = true;
			// 작은 글자를 픽셀에 맞춰 또렷하게 그린다
			TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);
			window.SourceInitialized += (s, e) => Shell.PaintCaption(window);
		}

		/// <summary>화면 요소 안에서 처음 찾은 종류. 없으면 null</summary>
		public static T Inside<T>(DependencyObject root) where T : DependencyObject
		{
			for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			{
				var child = VisualTreeHelper.GetChild(root, i);
				var found = child as T ?? Inside<T>(child);
				if (found != null) return found;
			}
			return null;
		}

		public static Style Named(string name) { return (Style)Application.Current.Resources[name]; }

		// ---- 글자 ----

		public static TextBlock Label(string text, double size = 13, bool bold = false, Brush color = null)
		{
			var block = new TextBlock { Text = text, FontSize = size, Foreground = color ?? Text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
			if (bold) block.FontWeight = FontWeights.SemiBold;
			return block;
		}

		/// <summary>화면 제목</summary>
		public static TextBlock Heading(string text)
		{
			var block = Label(text, 24, true);
			block.Margin = new Thickness(0, 0, 0, 14);
			AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level1);
			return block;
		}

		/// <summary>화면 안의 소제목</summary>
		public static TextBlock Section(string text)
		{
			var block = Label(text, 14, true);
			block.Margin = new Thickness(0, 16, 0, 8);
			AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
			return block;
		}

		/// <summary>흐린 설명</summary>
		public static TextBlock Note(string text) { return Label(text, 12, false, Muted); }

		/// <summary>목록이 비었을 때의 안내</summary>
		public static TextBlock Empty(string text)
		{
			var block = Label(text, 13, false, Muted);
			block.Margin = new Thickness(0, 12, 0, 12);
			return block;
		}

		/// <summary>UTC 시각을 고른 타임존으로 보인다</summary>
		public static string Stamp(DateTime time) { return Clock.Local(time).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); }

		public static string Size(long bytes)
		{
			if (bytes < 1024) return bytes + " B";
			return bytes < 1048576 ? Math.Round(bytes / 1024.0, MidpointRounding.AwayFromZero) + " KB" : (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
		}

		// ---- 단추와 입력칸 ----

		static Button Make(object content, string name, string style, Action click)
		{
			var button = new Button { Content = content };
			if (style != null) button.Style = Named(style);
			AutomationProperties.SetName(button, name);
			if (click != null) button.Click += (s, e) => click();
			return button;
		}

		public static Button Button(string text, Action click) { return Make(text, text, null, click); }

		/// <summary>화면에서 가장 중요한 단추</summary>
		public static Button Primary(string text, Action click) { return Make(text, text, "Primary", click); }

		/// <summary>테두리 없는 단추</summary>
		public static Button Flat(string text, Action click) { return Make(text, text, "Flat", click); }

		/// <summary>글자 링크</summary>
		public static Button Link(string text, Action click) { return Make(text, text, "Link", click); }

		/// <summary>그림만 있는 단추. name 은 도움말이자 화면 읽기 이름이다</summary>
		public static Button IconButton(string glyph, string name, Action click, double size = 14)
		{
			var button = Make(Glyph(glyph, size), name, "Icon", click);
			button.ToolTip = name;
			return button;
		}

		public static TextBox Input(string name, string hint = "", string value = "")
		{
			var box = new TextBox { Text = value ?? "" };
			AutomationProperties.SetName(box, name);
			// 빈 칸에 흐리게 보이는 안내로도 쓴다
			AutomationProperties.SetHelpText(box, hint);
			return box;
		}

		/// <summary>여러 줄 입력칸</summary>
		public static TextBox Memo(string name, string hint = "", string value = "")
		{
			var box = Input(name, hint, value);
			box.AcceptsReturn = true;
			box.TextWrapping = TextWrapping.Wrap;
			box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
			box.MinHeight = 72;
			box.VerticalContentAlignment = VerticalAlignment.Top;
			return box;
		}

		public static PasswordBox Secret(string name)
		{
			var box = new PasswordBox();
			AutomationProperties.SetName(box, name);
			return box;
		}

		public static CheckBox Check(string text, bool on = false, Action<bool> changed = null)
		{
			var box = new CheckBox { Content = text, IsChecked = on };
			AutomationProperties.SetName(box, text);
			if (changed != null) box.Click += (s, e) => changed(box.IsChecked == true);
			return box;
		}

		/// <summary>고르기 상자. 값은 Chosen 으로 읽는다. changed 는 사용자가 바꿀 때만이 아니라 코드로 바꿀 때도 온다</summary>
		public static ComboBox Select(string name, IEnumerable<KeyValuePair<string, string>> options, string chosen = null, Action<string> changed = null)
		{
			var box = new ComboBox { DisplayMemberPath = "Value", SelectedValuePath = "Key", ItemsSource = options.ToList() };
			AutomationProperties.SetName(box, name);
			if (chosen != null) box.SelectedValue = chosen;
			if (box.SelectedIndex < 0 && box.Items.Count > 0) box.SelectedIndex = 0;
			if (changed != null) box.SelectionChanged += (s, e) => changed(Chosen(box));
			return box;
		}

		public static KeyValuePair<string, string> Option(object value, string label)
		{
			return new KeyValuePair<string, string>(Convert.ToString(value, CultureInfo.InvariantCulture), label);
		}

		public static string Chosen(ComboBox box) { return box.SelectedValue as string; }

		// ---- 배치 ----

		static T Fill<T>(T panel, UIElement[] children) where T : Panel
		{
			foreach (var child in children) if (child != null) panel.Children.Add(child);
			return panel;
		}

		public static StackPanel Stack(params UIElement[] children) { return Fill(new StackPanel(), children); }

		/// <summary>가로로 놓고 넘치면 다음 줄로 내린다. 사이를 8 띄운다</summary>
		public static WrapPanel Row(params UIElement[] children)
		{
			foreach (var child in children.OfType<FrameworkElement>()) if (child.Margin == new Thickness()) child.Margin = new Thickness(0, 0, 8, 6);
			return Fill(new WrapPanel(), children);
		}

		/// <summary>둥근 흰 상자</summary>
		public static Border Card(UIElement child, double padding = 14)
		{
			return new Border { Background = Panel, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(padding), Margin = new Thickness(0, 0, 0, 8), Child = child };
		}

		/// <summary>눌러서 여는 목록의 한 줄</summary>
		public static Button CardButton(string title, string note, Action click, UIElement icon = null)
		{
			var text = Stack(Label(title, 14), string.IsNullOrEmpty(note) ? null : Note(note));
			var row = new DockPanel();
			if (icon != null)
			{
				((FrameworkElement)icon).Margin = new Thickness(0, 0, 10, 0);
				row.Children.Add(icon);
			}
			row.Children.Add(text);
			return Make(row, title, "Card", click);
		}

		/// <summary>목록 화면의 바탕. 흰 바탕에 가운데로 모으고 세로로 스크롤한다</summary>
		public static ScrollViewer Sheet(UIElement content, double width = 960)
		{
			((FrameworkElement)content).MaxWidth = width;
			return new ScrollViewer
			{
				Background = Panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
				Focusable = false, Content = new Border { Padding = new Thickness(32, 26, 32, 32), Child = content }
			};
		}

		// ---- 그림 ----

		/// <summary>Windows 에 들어 있는 아이콘 글꼴의 글자</summary>
		public static TextBlock Glyph(string glyph, double size = 14, Brush color = null)
		{
			var block = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
			if (color != null) block.Foreground = color;
			return block;
		}

		/// <summary>종류마다 몸통, 강조, 파낸 자리의 순서다</summary>
		static readonly Dictionary<string, string[]> Shapes = new Dictionary<string, string[]>
		{
			{ "페이지", new[] { "#3E86D8", "M7 2H17A3 3 0 0 1 20 5V19A3 3 0 0 1 17 22H7A3 3 0 0 1 4 19V5A3 3 0 0 1 7 2Z", "#BBD8F8", "M12 2H17V8L14.5 6L12 8Z", "M7 2H9V22H7ZM12 11H18V13H12ZM12 16H16V18H12Z" } },
			{ "라이브 문서", new[] { "#3E86D8", "M3 2H19V22H3Z", "#2FB35B", "M15 10L23 16L19 17L16 22Z", "M6 6H15V8H6ZM6 11H12V13H6Z" } },
			{ "화이트보드", new[] { "#E08A2C", "M5 3H19A4 4 0 0 1 23 7V16A4 4 0 0 1 19 20H5A4 4 0 0 1 1 16V7A4 4 0 0 1 5 3Z", "#FFD37A", "M14 8L21 19H7Z", "M4 10A4 4 0 1 0 12 10A4 4 0 1 0 4 10Z" } },
			{ "데이터베이스", new[] { "#7A6AD8", "M2 4H22V9H2ZM2 11H22V15H2ZM2 17H22V21H2Z", "#C5BCF5", "M2 4H8V9H2ZM2 11H8V15H2ZM2 17H8V21H2Z", "" } },
			{ "스마트 링크", new[] { "#1D9C9C", "M3 5H11V9H7V18H16V14H20V22H3Z", "#1468C6", "M12 2H22V12L18 9L11 16L8 13L15 6Z", "" } },
			{ "폴더", new[] { "#F0A51E", "M2 4H10L13 7H22V21H2Z", "#FFC83D", "M2 10H22V21H2Z", "" } },
			{ "블로그", new[] { "#D0588A", "M3 3H21V21H3Z", "#F9C6DA", "M6 15H13V19H6Z", "M6 7H18V9H6ZM6 11H18V13H6Z" } }
		};

		/// <summary>문서 종류의 그림. 모르는 종류는 페이지로 그린다</summary>
		public static FrameworkElement KindIcon(string kind, double size = 16)
		{
			string[] shape;
			if (kind == null || !Shapes.TryGetValue(kind, out shape)) shape = Shapes["페이지"];
			var canvas = new Canvas { Width = 24, Height = 24 };
			canvas.Children.Add(new Path { Fill = Color(shape[0]), Data = Geometry.Parse(shape[1]) });
			if (shape[4] != "") canvas.Children.Add(new Path { Fill = Panel, Data = Geometry.Parse(shape[4]) });
			canvas.Children.Add(new Path { Fill = Color(shape[2]), Data = Geometry.Parse(shape[3]) });
			return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
		}

		/// <summary>이름 첫 글자를 넣은 네모</summary>
		public static Border Initial(string name, double size = 20)
		{
			string first = string.IsNullOrEmpty(name) ? "?" : StringInfo.GetNextTextElement(name);
			return new Border
			{
				Width = size, Height = size, CornerRadius = new CornerRadius(size / 4), Background = Accent, VerticalAlignment = VerticalAlignment.Center,
				Child = new TextBlock { Text = first, Foreground = Brushes.White, FontSize = size * 0.58, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
			};
		}

		// ---- 메뉴 ----

		public static MenuItem Item(string text, Action click, string gesture = null, string glyph = null)
		{
			var item = new MenuItem { Header = text, InputGestureText = gesture ?? "" };
			AutomationProperties.SetName(item, text.Replace("_", ""));
			if (glyph != null) item.Icon = Glyph(glyph, 14, Accent);
			if (click != null) item.Click += (s, e) => { if (e.OriginalSource == item) click(); };
			return item;
		}

		const string Styles = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
	<Style x:Key='Focus'><Setter Property='Control.Template'><Setter.Value><ControlTemplate>
		<Rectangle Margin='-1' RadiusX='6' RadiusY='6' Stroke='#1468C6' StrokeThickness='1.5'/>
	</ControlTemplate></Setter.Value></Setter></Style>

	<ControlTemplate x:Key='Round' TargetType='ButtonBase'>
		<Border x:Name='box' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='5' SnapsToDevicePixels='True'>
			<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='{TemplateBinding VerticalContentAlignment}' RecognizesAccessKey='False'/>
		</Border>
	</ControlTemplate>

	<Style x:Key='Base' TargetType='ButtonBase'>
		<Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
		<Setter Property='Template' Value='{StaticResource Round}'/>
		<Setter Property='Background' Value='#FFFFFF'/>
		<Setter Property='BorderBrush' Value='#B7C9DD'/>
		<Setter Property='BorderThickness' Value='1'/>
		<Setter Property='Foreground' Value='#192A3C'/>
		<Setter Property='Padding' Value='12,5'/>
		<Setter Property='MinHeight' Value='30'/>
		<Setter Property='HorizontalContentAlignment' Value='Center'/>
		<Setter Property='VerticalContentAlignment' Value='Center'/>
		<Style.Triggers>
			<Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='#E6EFF9'/></Trigger>
			<Trigger Property='IsPressed' Value='True'><Setter Property='Background' Value='#CFE1F5'/></Trigger>
			<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
		</Style.Triggers>
	</Style>
	<Style TargetType='Button' BasedOn='{StaticResource Base}'/>
	<Style TargetType='ToggleButton' BasedOn='{StaticResource Base}'>
		<Style.Triggers><Trigger Property='IsChecked' Value='True'>
			<Setter Property='Background' Value='#CFE1F5'/><Setter Property='BorderBrush' Value='#8DB8E8'/>
		</Trigger></Style.Triggers>
	</Style>
	<Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource Base}'>
		<Setter Property='Background' Value='#1468C6'/><Setter Property='BorderBrush' Value='#1468C6'/><Setter Property='Foreground' Value='White'/>
		<Style.Triggers>
			<Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='#0F59AC'/></Trigger>
			<Trigger Property='IsPressed' Value='True'><Setter Property='Background' Value='#0B4990'/></Trigger>
		</Style.Triggers>
	</Style>
	<Style x:Key='Flat' TargetType='Button' BasedOn='{StaticResource Base}'>
		<Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/><Setter Property='Padding' Value='8,4'/>
	</Style>
	<Style x:Key='Icon' TargetType='Button' BasedOn='{StaticResource Flat}'>
		<Setter Property='Padding' Value='0'/><Setter Property='MinHeight' Value='0'/><Setter Property='Width' Value='28'/><Setter Property='Height' Value='28'/>
	</Style>
	<Style x:Key='Link' TargetType='Button' BasedOn='{StaticResource Flat}'>
		<Setter Property='Foreground' Value='#1468C6'/><Setter Property='Padding' Value='2,1'/><Setter Property='MinHeight' Value='0'/><Setter Property='Cursor' Value='Hand'/><Setter Property='HorizontalAlignment' Value='Left'/>
	</Style>
	<Style x:Key='Card' TargetType='Button' BasedOn='{StaticResource Base}'>
		<Setter Property='BorderBrush' Value='#DCE5EF'/><Setter Property='Padding' Value='14,9'/><Setter Property='Margin' Value='0,0,0,6'/>
		<Setter Property='HorizontalContentAlignment' Value='Stretch'/>
	</Style>
	<Style x:Key='Tool' TargetType='ToggleButton' BasedOn='{StaticResource Base}'>
		<Setter Property='Background' Value='Transparent'/><Setter Property='BorderBrush' Value='Transparent'/><Setter Property='Padding' Value='9,5'/><Setter Property='Margin' Value='1,0'/>
		<Style.Triggers>
			<Trigger Property='IsMouseOver' Value='True'><Setter Property='Background' Value='#DDE9F6'/></Trigger>
			<Trigger Property='IsChecked' Value='True'><Setter Property='Background' Value='#CFE1F5'/><Setter Property='BorderBrush' Value='#8DB8E8'/></Trigger>
		</Style.Triggers>
	</Style>

	<ControlTemplate x:Key='Field' TargetType='Control'>
		<Border x:Name='box' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='5' SnapsToDevicePixels='True'>
			<Grid>
				<TextBlock x:Name='hint' Visibility='Collapsed' Text='{TemplateBinding AutomationProperties.HelpText}' Foreground='#5F7388' Margin='{TemplateBinding Padding}' Padding='2,0,0,0' TextTrimming='CharacterEllipsis' IsHitTestVisible='False' VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
				<ScrollViewer x:Name='PART_ContentHost' Focusable='False'/>
			</Grid>
		</Border>
		<ControlTemplate.Triggers>
			<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#8DB8E8'/></Trigger>
			<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#1468C6'/></Trigger>
			<Trigger Property='TextBox.Text' Value=''><Setter TargetName='hint' Property='Visibility' Value='Visible'/></Trigger>
			<Trigger Property='IsEnabled' Value='False'><Setter TargetName='box' Property='Background' Value='#EEF1F5'/></Trigger>
		</ControlTemplate.Triggers>
	</ControlTemplate>
	<Style TargetType='TextBox'>
		<Setter Property='Template' Value='{StaticResource Field}'/><Setter Property='Background' Value='White'/><Setter Property='BorderBrush' Value='#B7C9DD'/>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='Padding' Value='7,5'/><Setter Property='MinHeight' Value='30'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='SelectionBrush' Value='#1468C6'/>
	</Style>
	<Style TargetType='PasswordBox'>
		<Setter Property='Template' Value='{StaticResource Field}'/><Setter Property='Background' Value='White'/><Setter Property='BorderBrush' Value='#B7C9DD'/>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='Padding' Value='7,5'/><Setter Property='MinHeight' Value='30'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='SelectionBrush' Value='#1468C6'/>
	</Style>
	<Style TargetType='CheckBox'><Setter Property='Foreground' Value='#192A3C'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='Padding' Value='6,0,0,0'/></Style>
	<Style TargetType='RadioButton'><Setter Property='Foreground' Value='#192A3C'/><Setter Property='VerticalContentAlignment' Value='Center'/><Setter Property='Padding' Value='6,0,0,0'/></Style>

	<Style TargetType='ComboBoxItem'>
		<Setter Property='Padding' Value='9,5'/><Setter Property='Foreground' Value='#192A3C'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
			<Border x:Name='box' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
			<ControlTemplate.Triggers>
				<Trigger Property='IsSelected' Value='True'><Setter TargetName='box' Property='Background' Value='#CFE1F5'/></Trigger>
				<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='box' Property='Background' Value='#E6EFF9'/></Trigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
	</Style>
	<Style TargetType='ComboBox'>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='Background' Value='White'/><Setter Property='BorderBrush' Value='#B7C9DD'/><Setter Property='MinHeight' Value='30'/><Setter Property='Padding' Value='10,5'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
		<Setter Property='MaxDropDownHeight' Value='360'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
			<Grid>
				<ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
					<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
						<Border x:Name='box' Background='White' BorderBrush='#B7C9DD' BorderThickness='1' CornerRadius='5' SnapsToDevicePixels='True'>
							<TextBlock Text='&#xE70D;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Foreground='#5F7388' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0'/>
						</Border>
						<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='#8DB8E8'/></Trigger></ControlTemplate.Triggers>
					</ControlTemplate></ToggleButton.Template>
				</ToggleButton>
				<ContentPresenter x:Name='shown' IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' ContentTemplateSelector='{TemplateBinding ItemTemplateSelector}' Margin='10,5,28,5' VerticalAlignment='Center'/>
				<TextBox x:Name='PART_EditableTextBox' Visibility='Hidden' Margin='1,1,26,1' MinHeight='0' BorderBrush='Transparent' Background='Transparent' IsReadOnly='{TemplateBinding IsReadOnly}'/>
				<Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Bottom' Focusable='False' PopupAnimation='None' IsOpen='{TemplateBinding IsDropDownOpen}'>
					<Border Background='White' BorderBrush='#B7C9DD' BorderThickness='1' CornerRadius='6' Padding='3' Margin='0,2,0,0' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}'>
						<ScrollViewer><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>
					</Border>
				</Popup>
			</Grid>
			<ControlTemplate.Triggers>
				<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.55'/></Trigger>
				<Trigger Property='IsEditable' Value='True'><Setter TargetName='shown' Property='Visibility' Value='Hidden'/><Setter TargetName='PART_EditableTextBox' Property='Visibility' Value='Visible'/></Trigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
	</Style>

	<Style x:Key='Thumb' TargetType='Thumb'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Thumb'>
		<Border x:Name='bar' CornerRadius='4' Background='#7F97B2' Margin='2'/>
		<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bar' Property='Background' Value='#4F6E90'/></Trigger></ControlTemplate.Triggers>
	</ControlTemplate></Setter.Value></Setter></Style>
	<Style x:Key='Empty' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style>
	<Style TargetType='ScrollBar'>
		<Setter Property='Background' Value='#E9EEF5'/><Setter Property='Width' Value='14'/><Setter Property='MinWidth' Value='14'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Border Background='{TemplateBinding Background}'><Track x:Name='PART_Track' IsDirectionReversed='True'>
			<Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource Empty}' Command='ScrollBar.PageUpCommand'/></Track.DecreaseRepeatButton>
			<Track.Thumb><Thumb Style='{StaticResource Thumb}' MinHeight='28'/></Track.Thumb>
			<Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Empty}' Command='ScrollBar.PageDownCommand'/></Track.IncreaseRepeatButton>
		</Track></Border></ControlTemplate></Setter.Value></Setter>
		<Style.Triggers><Trigger Property='Orientation' Value='Horizontal'>
			<Setter Property='Width' Value='Auto'/><Setter Property='MinWidth' Value='0'/><Setter Property='Height' Value='14'/><Setter Property='MinHeight' Value='14'/>
			<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'><Border Background='{TemplateBinding Background}'><Track x:Name='PART_Track'>
				<Track.DecreaseRepeatButton><RepeatButton Style='{StaticResource Empty}' Command='ScrollBar.PageLeftCommand'/></Track.DecreaseRepeatButton>
				<Track.Thumb><Thumb Style='{StaticResource Thumb}' MinWidth='28'/></Track.Thumb>
				<Track.IncreaseRepeatButton><RepeatButton Style='{StaticResource Empty}' Command='ScrollBar.PageRightCommand'/></Track.IncreaseRepeatButton>
			</Track></Border></ControlTemplate></Setter.Value></Setter>
		</Trigger></Style.Triggers>
	</Style>

	<Style TargetType='ToolTip'>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ToolTip'>
			<Border Background='#22364B' CornerRadius='4' Padding='8,4'><ContentPresenter TextElement.Foreground='White'/></Border>
		</ControlTemplate></Setter.Value></Setter>
	</Style>

	<Style TargetType='Menu'><Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='#192A3C'/></Style>
	<Style TargetType='ContextMenu'>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='FontFamily' Value='Segoe UI, Malgun Gothic'/><Setter Property='FontSize' Value='13'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
			<Border Background='White' BorderBrush='#B7C9DD' BorderThickness='1' CornerRadius='6' Padding='4' SnapsToDevicePixels='True'>
				<ScrollViewer VerticalScrollBarVisibility='Auto'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle'/></ScrollViewer>
			</Border>
		</ControlTemplate></Setter.Value></Setter>
	</Style>
	<Style x:Key='{x:Static MenuItem.SeparatorStyleKey}' TargetType='Separator'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Border Height='1' Background='#DCE5EF' Margin='8,4'/></ControlTemplate></Setter.Value></Setter></Style>
	<ControlTemplate x:Key='TopMenu' TargetType='MenuItem'>
		<Border x:Name='box' Background='Transparent' CornerRadius='5' Padding='11,5'>
			<Grid>
				<ContentPresenter ContentSource='Header' RecognizesAccessKey='True'/>
				<Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Bottom' HorizontalOffset='-11' VerticalOffset='5' Focusable='False' IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
					<Border Background='White' BorderBrush='#B7C9DD' BorderThickness='1' CornerRadius='6' Padding='4' MinWidth='200'>
						<ScrollViewer VerticalScrollBarVisibility='Auto'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/></ScrollViewer>
					</Border>
				</Popup>
			</Grid>
		</Border>
		<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='box' Property='Background' Value='#D5E4F4'/></Trigger></ControlTemplate.Triggers>
	</ControlTemplate>
	<Style TargetType='MenuItem'>
		<Setter Property='Foreground' Value='#192A3C'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
			<Border x:Name='box' Background='Transparent' CornerRadius='4' MinHeight='28' SnapsToDevicePixels='True'>
				<Grid x:Name='row'>
					<Grid.ColumnDefinitions><ColumnDefinition Width='32'/><ColumnDefinition/><ColumnDefinition Width='Auto'/><ColumnDefinition Width='24'/></Grid.ColumnDefinitions>
					<ContentPresenter ContentSource='Icon' HorizontalAlignment='Center' VerticalAlignment='Center'/>
					<TextBlock x:Name='check' Visibility='Collapsed' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' Foreground='#1468C6' HorizontalAlignment='Center' VerticalAlignment='Center'/>
					<ContentPresenter Grid.Column='1' ContentSource='Header' RecognizesAccessKey='True' VerticalAlignment='Center'/>
					<TextBlock Grid.Column='2' Text='{TemplateBinding InputGestureText}' Foreground='#5F7388' Margin='28,0,0,0' VerticalAlignment='Center'/>
					<TextBlock x:Name='arrow' Grid.Column='3' Visibility='Collapsed' Text='&#xE76C;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Foreground='#5F7388' HorizontalAlignment='Center' VerticalAlignment='Center'/>
					<Popup x:Name='PART_Popup' AllowsTransparency='True' Placement='Right' HorizontalOffset='2' VerticalOffset='-5' Focusable='False' IsOpen='{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}'>
						<Border Background='White' BorderBrush='#B7C9DD' BorderThickness='1' CornerRadius='6' Padding='4' MinWidth='180'>
							<ScrollViewer VerticalScrollBarVisibility='Auto'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Cycle' KeyboardNavigation.TabNavigation='Cycle'/></ScrollViewer>
						</Border>
					</Popup>
				</Grid>
			</Border>
			<ControlTemplate.Triggers>
				<Trigger Property='IsHighlighted' Value='True'><Setter TargetName='box' Property='Background' Value='#DDE9F6'/></Trigger>
				<Trigger Property='IsChecked' Value='True'><Setter TargetName='check' Property='Visibility' Value='Visible'/></Trigger>
				<Trigger Property='HasItems' Value='True'><Setter TargetName='arrow' Property='Visibility' Value='Visible'/></Trigger>
				<Trigger Property='IsEnabled' Value='False'><Setter TargetName='row' Property='Opacity' Value='0.4'/></Trigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
		<Style.Triggers>
			<Trigger Property='Role' Value='TopLevelHeader'><Setter Property='Template' Value='{StaticResource TopMenu}'/></Trigger>
			<Trigger Property='Role' Value='TopLevelItem'><Setter Property='Template' Value='{StaticResource TopMenu}'/></Trigger>
		</Style.Triggers>
	</Style>

	<ControlTemplate x:Key='ListRow' TargetType='ListBoxItem'>
		<Border x:Name='box' Background='Transparent' CornerRadius='4' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
		<ControlTemplate.Triggers>
			<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#E6EFF9'/></Trigger>
			<Trigger Property='IsSelected' Value='True'><Setter TargetName='box' Property='Background' Value='#CFE1F5'/></Trigger>
		</ControlTemplate.Triggers>
	</ControlTemplate>
	<Style TargetType='ListBoxItem'>
		<Setter Property='Padding' Value='9,6'/><Setter Property='Foreground' Value='#192A3C'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/><Setter Property='Template' Value='{StaticResource ListRow}'/>
	</Style>
	<Style TargetType='ListBox'><Setter Property='BorderBrush' Value='#C6D4E4'/><Setter Property='Background' Value='White'/><Setter Property='Padding' Value='3'/><Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/></Style>

	<Style x:Key='Tree' TargetType='TreeViewItem'>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='FocusVisualStyle' Value='{x:Null}'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TreeViewItem'>
			<StackPanel>
				<Border x:Name='box' Background='Transparent' CornerRadius='5' MinHeight='29' BorderThickness='1' BorderBrush='Transparent'>
					<Grid Margin='{TemplateBinding Padding}'>
						<Grid.ColumnDefinitions><ColumnDefinition Width='22'/><ColumnDefinition/></Grid.ColumnDefinitions>
						<ToggleButton x:Name='toggle' Focusable='False' AutomationProperties.Name='펼치기 또는 접기' IsChecked='{Binding IsExpanded, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
							<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='Transparent'>
								<TextBlock x:Name='mark' Text='&#xE76C;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Foreground='#3D7DC4' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
								<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='mark' Property='Text' Value='&#xE70D;'/></Trigger></ControlTemplate.Triggers>
							</ControlTemplate></ToggleButton.Template>
						</ToggleButton>
						<ContentPresenter x:Name='PART_Header' Grid.Column='1' ContentSource='Header'/>
					</Grid>
				</Border>
				<ItemsPresenter x:Name='items'/>
			</StackPanel>
			<ControlTemplate.Triggers>
				<Trigger Property='IsExpanded' Value='False'><Setter TargetName='items' Property='Visibility' Value='Collapsed'/></Trigger>
				<Trigger Property='HasItems' Value='False'><Setter TargetName='toggle' Property='Visibility' Value='Hidden'/></Trigger>
				<Trigger SourceName='box' Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#EDF3FA'/></Trigger>
				<Trigger Property='IsSelected' Value='True'><Setter TargetName='box' Property='Background' Value='#CFE1F5'/></Trigger>
				<MultiTrigger><MultiTrigger.Conditions><Condition Property='IsSelected' Value='True'/><Condition Property='IsSelectionActive' Value='True'/></MultiTrigger.Conditions><Setter TargetName='box' Property='BorderBrush' Value='#8DB8E8'/></MultiTrigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
	</Style>

	<Style x:Key='Tab' TargetType='TabItem'>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TabItem'>
			<Border x:Name='box' Background='White' BorderBrush='#C6D4E4' BorderThickness='1,1,1,0' CornerRadius='5,5,0,0' Margin='0,0,3,0' Height='30' MinWidth='96' MaxWidth='230' SnapsToDevicePixels='True'>
				<ContentPresenter ContentSource='Header'/>
			</Border>
			<ControlTemplate.Triggers>
				<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#E6EFF9'/></Trigger>
				<Trigger Property='IsSelected' Value='True'><Setter TargetName='box' Property='Background' Value='#1468C6'/><Setter TargetName='box' Property='BorderBrush' Value='#1468C6'/><Setter Property='Foreground' Value='White'/><Setter Property='FontWeight' Value='SemiBold'/></Trigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
	</Style>
	<Style x:Key='Tabs' TargetType='TabControl'><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TabControl'>
		<ScrollViewer HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Disabled' CanContentScroll='False' Focusable='False'>
			<StackPanel Orientation='Horizontal' IsItemsHost='True' KeyboardNavigation.TabNavigation='Once'/>
		</ScrollViewer>
	</ControlTemplate></Setter.Value></Setter></Style>

	<Style TargetType='GridViewColumnHeader'>
		<Setter Property='Foreground' Value='#5F7388'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='GridViewColumnHeader'>
			<Grid Background='#F3F6FA'>
				<Border BorderBrush='#C6D4E4' BorderThickness='0,0,1,1' Padding='9,6'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/></Border>
				<Thumb x:Name='PART_HeaderGripper' Width='7' Cursor='SizeWE' HorizontalAlignment='Right' Opacity='0'/>
			</Grid>
		</ControlTemplate></Setter.Value></Setter>
	</Style>
	<Style TargetType='ListViewItem'>
		<Setter Property='Foreground' Value='#192A3C'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/><Setter Property='FocusVisualStyle' Value='{StaticResource Focus}'/>
		<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListViewItem'>
			<Border x:Name='box' Background='Transparent' BorderBrush='#E3EAF2' BorderThickness='0,0,0,1' Padding='3,5'><GridViewRowPresenter VerticalAlignment='Center'/></Border>
			<ControlTemplate.Triggers>
				<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#EDF3FA'/></Trigger>
				<Trigger Property='IsSelected' Value='True'><Setter TargetName='box' Property='Background' Value='#CFE1F5'/></Trigger>
			</ControlTemplate.Triggers>
		</ControlTemplate></Setter.Value></Setter>
	</Style>
	<Style TargetType='ListView'><Setter Property='BorderBrush' Value='#C6D4E4'/><Setter Property='Background' Value='White'/></Style>
</ResourceDictionary>";
	}
}
