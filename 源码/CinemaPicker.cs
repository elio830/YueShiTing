using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    // Each journal entry owns its screening tags. A release is never inferred
    // from the film's year, the viewing date or the number of prior entries.
    sealed class CinemaPicker : WrapPanel
    {
        internal readonly CheckBox Theater = TagBox("影院", "这次在电影院观看。取消影院会同时取消重映。");
        internal readonly CheckBox Replay = TagBox("重映", "这次看的是重映场。勾选重映会同时标记影院。");
        readonly TextBox date;
        readonly TextBlock hint = T("填完整日期可计入年度影院总结", 11, Muted);
        bool updating;
        internal event Action Changed;

        internal bool Cinema => Visibility == Visibility.Visible && Theater.IsChecked == true;
        internal bool ReRelease => Cinema && Replay.IsChecked == true;

        static CheckBox TagBox(string label, string tip)
        {
            var box = new CheckBox { Content=label, ToolTip=tip, FontSize=13, MinHeight=28,
                MinWidth=56, VerticalAlignment=VerticalAlignment.Center };
            return UI.Name(box,label);
        }

        internal CinemaPicker(TextBox date, Work work = null)
        {
            this.date = date;
            if (date != null)
            {
                Margin = new Thickness(0,0,0,9);
                Children.Add(Gap(T("观影标签",13,Ink,true),0,0,12,0));
                date.TextChanged += (s,e) => Refresh();
            }
            Children.Add(Gap(Theater,0,0,9,0));
            Children.Add(Gap(Replay,0,0,7,0));
            if(date!=null) Children.Add(hint);
            Theater.Checked += Toggle;
            Theater.Unchecked += Toggle;
            Replay.Checked += Toggle;
            Replay.Unchecked += Toggle;
            Set(work?.Cinema==true,work?.ReRelease==true);
            UpdateKind(work?.Kind,work?.Form);
        }

        void Toggle(object sender,RoutedEventArgs e)
        {
            if(updating)return;
            bool replay=Replay.IsChecked==true;
            bool theater=Theater.IsChecked==true;
            if(sender==Replay && replay)theater=true;
            if(sender==Theater && !theater)replay=false;
            Set(theater,replay);
            Changed?.Invoke();
        }

        internal void Set(bool cinema,bool reRelease)
        {
            updating=true;
            try
            {
                Theater.IsChecked=cinema || reRelease;
                Replay.IsChecked=reRelease;
            }
            finally { updating=false; }
            Refresh();
        }

        void Refresh()
        {
            Theater.Foreground=B(Cinema?GreenText:Ink);
            Replay.Foreground=B(ReRelease?Rust:Ink);
            Theater.FontWeight=Cinema?FontWeights.Bold:FontWeights.Normal;
            Replay.FontWeight=ReRelease?FontWeights.Bold:FontWeights.Normal;
            hint.Visibility=Cinema && date!=null && !TrailDate.Experienced(date.Text.Trim()).Exact ?
                Visibility.Visible : Visibility.Collapsed;
        }

        internal void UpdateKind(string kind,string form)
        {
            // Temporary automatic search results can change kind while typing.
            // Keep the choice in the editor, but never save a hidden tag.
            Visibility=CinemaVisit.Eligible(kind,form)?Visibility.Visible:Visibility.Collapsed;
            Refresh();
        }

        internal bool ConfirmChange(Window owner,Work original,string kind,string form)
        {
            if(CinemaVisit.Eligible(kind,form))return true;
            int affected=(original.Cinema?1:0)+(original.Experiences?.Count(e=>e.Cinema)??0);
            return affected==0 || EntryDialog.Ask(owner,
                "改为这个类别后，会移除"+affected+"次观影的影院和重映标签，手记、日期和评分都保留。",
                "移除标签并保存","返回修改","更改作品类别");
        }

        internal void Apply(Work work)
        {
            work.Cinema=Cinema;
            work.ReRelease=ReRelease;
            CinemaVisit.ClearInvalid(work);
        }
    }
}
