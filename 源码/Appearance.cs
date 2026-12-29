using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        readonly Image backdrop = new Image { Stretch = Stretch.UniformToFill, IsHitTestVisible = false };
        bool appearancePage, nightLook;
        int photoOpacity = 18;
        string LookPath => Path.Combine(Path.GetDirectoryName(path), "外观设置.txt");
        string BackdropPath => Path.Combine(Path.GetDirectoryName(path), "主界面背景.jpg");

        // Choose the saved palette before parsing XAML on startup. A dark-mode
        // launch previously created and immediately discarded the daylight resources.
        internal static (bool night,int opacity) SavedLook(string library)
        {
            var file = Path.Combine(Path.GetDirectoryName(library),"外观设置.txt");
            bool night = false;
            int opacity = 18;
            try
            {
                if (File.Exists(file))
                {
                    var values = File.ReadAllText(file).Trim().Split('|');
                    night = values[0]=="night";
                    if (values.Length>1 && int.TryParse(values[1],NumberStyles.None,CultureInfo.InvariantCulture,out var strength))
                        opacity = Math.Max(0,Math.Min(35,strength));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return (night, opacity);
        }

        void LoadAppearance()
        {
            (nightLook, photoOpacity) = SavedLook(path);
            try
            {
                if (File.Exists(BackdropPath) && new FileInfo(BackdropPath).Length <= 8 * 1024 * 1024)
                    backdrop.Source = Pictures.Read(File.ReadAllBytes(BackdropPath), 0);
            }
            catch (Exception) { /* A missing or damaged optional photo must not block the library. */ }
            ApplyAppearance();
        }

        void ApplyAppearance()
        {
            if (Night!=nightLook) Resources(Application.Current,nightLook);
            Style = (Style)Application.Current.FindResource(typeof(Window));
            frame.Background = B(Paper);
            // Dark screens tolerate less variation behind text than the daylight palette.
            backdrop.Opacity = photoOpacity * (nightLook ? 0.007 : 0.01);
        }

        static void StoreLookFile(string file, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var pending = Data.PendingFile(file);
            try
            {
                File.WriteAllBytes(pending, bytes);
                if (File.Exists(file)) File.Replace(pending, file, null);
                else File.Move(pending, file);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        internal void SetAppearance(bool night, int strength)
        {
            strength = Math.Max(0,Math.Min(35,strength));
            StoreLookFile(LookPath, Encoding.UTF8.GetBytes((night ? "night" : "day") + "|" + strength.ToString(CultureInfo.InvariantCulture)));
            nightLook = night;
            photoOpacity = strength;
            ApplyAppearance();
        }

        internal void SetBackdrop(string source)
        {
            if (source==null)
            {
                File.Delete(BackdropPath);
                backdrop.Source = null;
                return;
            }
            byte[] bytes;
            using (var input=File.OpenRead(source))
            {
                Data.Check(input.Length>0 && input.Length<=20*1024*1024,"请选择一张不超过 20 MB 的图片。");
                var frame = BitmapDecoder.Create(input,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
                int width=frame.PixelWidth, height=frame.PixelHeight;
                Data.Check(width>0 && height>0 && (long)width*height<=80000000, "图片尺寸过大，请缩小后再试。");
                input.Position = 0;
                using (var copy = new MemoryStream())
                {
                    input.CopyTo(copy);
                    var image = Pictures.Read(copy.ToArray(), Math.Max(1,(int)(width*Math.Min(1.0,1600.0/Math.Max(width,height)))));
                    var jpeg = new JpegBitmapEncoder { QualityLevel=86 };
                    jpeg.Frames.Add(BitmapFrame.Create(image));
                    using (var output = new MemoryStream()) { jpeg.Save(output); bytes = output.ToArray(); }
                }
            }
            StoreLookFile(BackdropPath, bytes);
            backdrop.Source = Pictures.Read(bytes, 0);
        }

        void ShowAppearance()
        {
            StopDiscovery();
            StopNine();
            details?.Stop(); details = null; openId = null;
            appearancePage = true;
            Sidebar();
            var p = BasePage();
            page.Content = p;
            DockTop(p,V(HeadingText("外观设置",29),Gap(T("给阅视听换个样子。设置和背景图只保存在这台电脑。",13,Muted),0,5,0,14)));
            var slider = Name(new Slider { Minimum=0, Maximum=35, TickFrequency=1, IsSnapToTickEnabled=true, Value=photoOpacity, Width=155 },"背景浓度");
            var strength = T(photoOpacity + "%", 13, Muted);
            slider.ValueChanged += (o,e)=>strength.Text=(int)slider.Value + "%";
            void Change(Action operation,string ok)
            {
                try { operation(); ShowAppearance(); Notify(ok); }
                catch (Exception e) { Notify("未能更新外观："+e.Message); }
            }
            Button Preview(bool dark)
            {
                string label = dark ? "夜间模式" : "日间模式";
                bool selected = dark == nightLook;
                var button = Btn(label, () => Change(() => SetAppearance(dark,(int)slider.Value), "已切换到" + label));
                button.Padding = new Thickness(6);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Background = B(selected ? Soft : White);
                button.BorderBrush = B(selected ? GreenText : Line);
                button.BorderThickness = new Thickness(selected ? 2 : 1);
                var picture = new Border { Height=115, Background=(dark ? NightArt : LibraryArt).Value, CornerRadius=new CornerRadius(5) };
                picture.SizeChanged += (o,e) => picture.Height = Math.Max(70, e.NewSize.Width / 3);
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                var caption = Ends(T(label,14,Ink,true), T(selected ? "使用中" : "",12,GreenText));
                button.Content = V(picture, Gap(caption,9,10,9,5));
                return button;
            }
            var choose = Btn("选择背景图…",()=>
            {
                var dialog = new OpenFileDialog { Filter="图片 (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp", Title="选择主界面背景图" };
                if (dialog.ShowDialog(this)==true) Change(()=>SetBackdrop(dialog.FileName),"已更换主界面背景图");
            },true);
            var remove = Btn("恢复默认背景",()=>Change(()=>SetBackdrop(null),"已恢复默认背景"));
            remove.IsEnabled = backdrop.Source!=null || File.Exists(BackdropPath);
            var background = Card(V(T("主界面背景",18,Ink,true),
                Gap(T("背景显示在内容区，卡片保持纯色，便于阅读。原图移动或删除后仍可使用。",13,Muted),0,6,0,11),
                Wrap(choose,remove), Gap(Wrap(T("背景浓度",13,Muted),slider,strength,Small("应用浓度",()=>Change(()=>SetAppearance(nightLook,(int)slider.Value),"已调整背景浓度"))),0,9)));
            p.Children.Add(Scroll(V(Gap(Pair(Preview(false), Preview(true)),0,2,0,16), background)));
        }
    }
}
