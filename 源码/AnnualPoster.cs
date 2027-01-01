using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using static Journal.UI;

namespace Journal
{
    static class AnnualPoster
    {
        internal static void Open(Window owner, TrailSummary year)
        {
            var choices=YearPoster.Choices(year);
            var labels=new[] {"仅统计","封面墙"}.Concat(choices.Select(c=>c.Heading)).ToArray();
            Show(owner,false,year.Year+"年 · "+YearReview.Title(year),labels,(index,mode)=>
            {
                var selected=index==1 ? YearPoster.Gallery : index>1 ? choices[index-2] : null;
                return YearPoster.Picture(year,mode==1,selected,mode==2);
            });
        }

        internal static void Show(Window owner,bool cinema,string filename,string[] choices,Func<int,int,BitmapSource> render)
        {
            string heading=cinema?"影院海报":"年度海报";
            var window=new Window
            {
                Title=heading+" · 阅视听", Owner=owner, ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner, Background=B(Paper),
                Width=Math.Min(744,SystemParameters.WorkArea.Width), MinWidth=490,
                Height=Math.Min(940,SystemParameters.WorkArea.Height), MinHeight=390
            };
            var panel=new DockPanel { Margin=new Thickness(18) };
            window.Content=panel;
            var options=Name(Combo(choices),cinema?"影院海报内容":"海报内容");
            options.MinWidth=148;
            var theme=Name(Combo(cinema ? new[]{"日场","夜场"} : new[]{"晨光","夜航","唱片"}),"海报配色");
            theme.SelectedIndex=Night ? 1:0;
            theme.MinWidth=95;
            var image=Name(new Image { Stretch=Stretch.Uniform },cinema?"年度影院海报":"年度分享海报");
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            var status=T("",12,Muted);
            var zoom=Small("放大预览",null);
            zoom.HorizontalAlignment=HorizontalAlignment.Left;
            var close=Small("关闭",()=>window.Close());
            var copy=Small("复制海报",null);
            var save=Btn("保存海报",null,true);
            var top=Ends(HeadingText(heading,23),H(theme,Gap(options,8),Gap(close,10)));
            Desk.DockTop(panel,Gap(top,0,0,0,13));
            var bottom=V(Gap(Ends(zoom,H(copy,Gap(save,8))),0,12),Gap(status,0,7));
            DockPanel.SetDock(bottom,Dock.Bottom);
            panel.Children.Add(bottom);
            panel.Children.Add(Card(image,Rail,10,null));
            BitmapSource preview=null;
            void Draw()
            {
                preview=null;
                image.Source=null;
                copy.IsEnabled=save.IsEnabled=false;
                if(options.SelectedIndex<0 || theme.SelectedIndex<0) return;
                try
                {
                    preview=render(options.SelectedIndex,theme.SelectedIndex);
                    image.Source=preview;
                    copy.IsEnabled=save.IsEnabled=true;
                    string label=Val(options);
                    bool anonymous=label=="仅统计" || label=="我与大众评分";
                    status.Foreground=B(anonymous?Muted:Rust);
                    status.Text=anonymous ? "只显示统计数据，不含作品名、署名、照片或手记。" :
                        label=="偏爱创作者" ? "含创作者姓名和高分作品数，请在分享前确认。" :
                        "含作品名、可用封面和已有评分，请在分享前确认。";
                }
                catch(Exception ex) { status.Text="生成海报失败，"+ex.Message; }
            }
            copy.Click+=(o,e)=>
            {
                if(preview==null)return;
                try { Clipboard.SetImage(preview); status.Text="已复制"+heading+"。"; }
                catch(Exception ex) { status.Text="复制失败，可改用保存海报。"+ex.Message; }
            };
            save.Click+=(o,e)=>
            {
                if(preview==null)return;
                var snapshot=preview;
                try
                {
                    var dialog=new SaveFileDialog { Filter="PNG 图片 (*.png)|*.png", DefaultExt=".png",
                        AddExtension=true, FileName=filename+"（"+Val(options)+"）.png" };
                    if(dialog.ShowDialog(window)!=true)return;
                    Data.AtomicExport(dialog.FileName,file=>NineWorks.WritePng(file,snapshot),".png");
                    status.Text="已保存 "+Path.GetFileName(dialog.FileName);
                }
                catch(Exception ex) { status.Text="保存失败，"+ex.Message; }
            };
            theme.SelectionChanged+=(o,e)=>Draw();
            options.SelectionChanged+=(o,e)=>Draw();
            zoom.Click+=(o,e)=>window.WindowState=window.WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            window.StateChanged+=(o,e)=>
            {
                zoom.Content=window.WindowState==WindowState.Maximized?"还原预览":"放大预览";
                Name(zoom,(string)zoom.Content);
            };
            window.PreviewKeyDown+=(o,e)=>
            {
                if(e.Key!=Key.Escape || options.IsDropDownOpen || theme.IsDropDownOpen)return;
                e.Handled=true;
                if(window.WindowState==WindowState.Maximized)window.WindowState=WindowState.Normal;
                else window.Close();
            };
            Draw();
            window.ShowDialog();
        }
    }
}
