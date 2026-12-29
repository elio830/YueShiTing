using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        readonly Random wishChooser=new Random();

        bool PlanWish(Pick pick)
        {
            var prior=lib.Plan(pick);
            var first=Name(new CheckBox{Content="优先体验",IsChecked=prior?.First==true},"优先体验");
            var why=Name(Box(prior?.Reason,96),"想体验的原因");
            why.MaxLength=240;
            var editor=new Editor(this,"待体验计划","《"+pick.Display+"》的备注只保存在本地作品库和私人备份中。",()=>{
                ChangeDiscovery(next=>next.Plan(pick,first.IsChecked==true,why.Text));
            },450);
            editor.Fields.Children.Add(Gap(first,0,0,0,14));
            editor.Fields.Children.Add(Field("为什么想读、想看或想听？",why));
            editor.Fields.Children.Add(Gap(T("最多240字。移出清单或记到作品库后，这条计划会一并移除。",12,Muted),0,7));
            editor.Loaded+=(s,e)=>{why.Focus();why.CaretIndex=why.Text.Length;};
            return editor.ShowDialog()==true;
        }

        static TextBlock WishLabel(WishPlan plan)
        {
            var line=T(string.Join("   ",new[]{plan.First?"优先体验":null,plan.Reason}.Where(Data.Filled)),13,
                plan.First?Rust:GreenText,plan.First);
            line.ToolTip=plan.Reason;
            line.TextTrimming=TextTrimming.CharacterEllipsis;
            line.MaxHeight=42;
            return line;
        }
    }
}
