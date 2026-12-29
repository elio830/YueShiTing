using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        // A title match is a prompt to compare, never proof that two releases are
        // interchangeable. Read only public identity fields until the reader chooses.
        internal Window VersionCheck(Pick candidate,List<Work> saved,Action<string> again)
        {
            var win=ToolWindow(this,"核对库内同名作品",710,590);
            var root=new DockPanel();
            win.Content=new Border{Background=B(Paper),Padding=new Thickness(22),Child=root};
            var close=Small("返回",win.Close);
            close.IsCancel=true;
            DockTop(root,Gap(Ends(HeadingText("核对库内同名作品",22),close),0,0,0,10));
            string Identifiers(MatchItem m,string imdb)
            {
                return string.Join("  ·  ",new[]{
                    Data.Filled(m?.Isbn)?"ISBN "+m.Isbn:null,Data.Filled(imdb)?"IMDb "+imdb:null,
                    Data.Filled(m?.TranslatorCredit)?m.TranslatorCredit:null
                }.Where(Data.Filled));
            }
            string line=string.Join("  ·  ",new[]{candidate.Kind,candidate.By,candidate.Year,candidate.Item?.Publisher}.Where(Data.Filled));
            var block=OrganizerList.Info("当前候选  /  "+candidate.Display,line,Identifiers(candidate.Item,candidate.Imdb??candidate.Item?.Imdb),GreenText);
            DockTop(root,Gap(Card(block,Tint(candidate.Kind),13,null),0,0,0,9));
            DockTop(root,T("下列作品与候选同名，作者或版本可能不同。确认是同一部时可以再记一次，其他版本请返回后单独添加。",12,Muted));
            var list=new OrganizerList();
            root.Children.Add(list);
            list.Redraw=()=>{
                foreach(var row in list.Show(saved,"没有可供对照的记录。","已有手记"))
                {
                    var item=row.External?.Item??row.Discovered?.Item;
                    var detail=string.Join("   ·   ",new[]{Identifiers(item,item?.Imdb??row.Discovered?.Imdb), WorkTimes(row),
                        ((row.Experiences?.Count??0)+1)+" 次体验"}.Where(Data.Filled));
                    var info=OrganizerList.Info(row.Title,EntryLine(row),detail,Muted);
                    bool Different(string a,string b)=>Data.Filled(a) && Data.Filled(b) && a!=b;
                    string conflict=
                        Different(candidate.Item?.Imdb??candidate.Imdb,item?.Imdb??row.Discovered?.Imdb) ? "IMDb 编号不同" :
                        Different(candidate.Item?.Isbn,item?.Isbn) ? "ISBN 不同" :
                        Different(candidate.Item?.Year??candidate.Year,item?.Year??row.Discovered?.Year) ? "年份不同" :
                        EntryMatch.Possible(candidate,row) ? null : "署名或版本尚未核实";
                    if(conflict!=null)
                    {
                        info.Children.Add(Gap(T(conflict+" · 建议单独添加",12,Rust,true),0,5));
                        list.AddRow(info,Small("返回列表",win.Close));
                    }
                    else list.AddRow(info,Small("再记一次",()=>{win.Close();again(row.Id);}));
                }
            };
            list.First();
            return win;
        }

        void CompareBeforeAdding(Pick candidate,List<Work> similar,Action refresh)
        {
            string chosen=null;
            VersionCheck(candidate,similar,id=>chosen=id).ShowDialog();
            if(chosen==null)return;
            var existing=lib.Works.FirstOrDefault(w=>w.Id==chosen);
            if(existing==null)return;
            bool saved=false;
            Forms.LogExperience(this,Experience.Again(existing),v=>{ SaveWork(v,false);saved=true; });
            if(saved)refresh();
        }
    }
}
