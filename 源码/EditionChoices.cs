using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static Journal.UI;

namespace Journal
{
    partial class Lens
    {
        // Starting from the selected subject also works for homonyms and ISBN searches.
        internal void SwitchEdition()=>ChooseBook(Current?.Item);
        internal bool ChoosingBook { get; private set; }
        internal async void ChooseBook(MatchItem selected)
        {
            if(!Catalog.EditionCandidate(selected)){ Search(query,kind,creator,true);return; }
            var t=Next();
            ChoosingBook=true;
            status.Text="正在查找这本书的其他版本…";
            Buttons();
            List<MatchItem> rows;
            try
            {
                rows=await Task.Run(()=>online ? Catalog.BookFamily(selected,t) : Task.FromResult(Catalog.CachedEditions(selected)),t);
            }
            catch { if(t.IsCancellationRequested)return; rows=new List<MatchItem>(); }
            if(t.IsCancellationRequested)return;
            var title=selected.Name;
            if(rows.Count<=1)
            {
                Search(title,"书籍",selected.Who,true,seed:selected);
                return;
            }
            Working=false;
            heading.Text="选书的版本";
            query=title; kind="书籍";
            Picked=null;Current=null;
            status.Text="按封面选择你读过的版本。";
            body.Children.Clear();
            EditionChoices(rows,false);
            Buttons(Small("按书名重搜",()=>Search(title,"书籍",selected.Who,true,seed:selected)));
        }

        const int EditionPageSize=6;
        readonly SemaphoreSlim imageSlots=new SemaphoreSlim(3);
        readonly Dictionary<string,Task<byte[]>> thumbnails=new Dictionary<string,Task<byte[]>>();
        static string ImageKey(MatchItem m)=>Catalog.EditionId(m)+"|"+m.Pic;

        byte[] ChoiceThumbnail(MatchItem m)
        {
            if(Catalog.EditionCandidate(m) && thumbnails.TryGetValue(ImageKey(m),out var task)
                && task.Status==TaskStatus.RanToCompletion)return task.Result;
            return null;
        }

        async Task<byte[]> Thumbnail(MatchItem m,CancellationToken token)
        {
            try
            {
                await imageSlots.WaitAsync(token);
                try { return await Task.Run(()=>Catalog.BookThumbnail(m,online,token),token); }
                finally { imageSlots.Release(); }
            }
            catch { return null; }
        }

        Button EditionButton(MatchItem m)
        {
            var label=string.Join("  ·  ",new[]{m.Publisher,m.Year,m.Binding}.Where(Data.Filled));
            var author=string.Join("  /  ",new[]{m.Who,m.TranslatorCredit}.Where(Data.Filled));
            var button=Btn("选择 "+m.Name+" "+label+" "+author+" "+m.Isbn,()=>{
                Select(m);
                heading.BringIntoView();
            });
            button.Tag=m;
            button.Padding=new Thickness(9,8,9,8);
            button.Background=B(White);
            button.BorderBrush=B(Line);
            button.BorderThickness=new Thickness(1);
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            var grid=Columns("74","*");
            var art=new Grid{Width=62,Height=88,Background=B(Tint("书籍")),HorizontalAlignment=HorizontalAlignment.Left};
            var hint=T("暂无封面",11,Muted);
            hint.HorizontalAlignment=HorizontalAlignment.Center;
            art.Children.Add(hint);
            var cover=new Image{Stretch=Stretch.Uniform};
            art.Children.Add(cover);
            At(grid,art,0);
            var detail=V(Ends(T(m.Name,14,Ink,true),Gap(T("选择  ›",12,Rust,true),5)),
                Gap(T(Data.Filled(label)?label:"出版信息待核对",13,Green,true),0,3));
            if(Data.Filled(author))detail.Children.Add(Gap(T(author,12,Muted),0,3));
            if(Data.Filled(m.Isbn))detail.Children.Add(Gap(T("ISBN "+m.Isbn,11,Muted),0,3));
            detail.VerticalAlignment=VerticalAlignment.Center;
            At(grid,detail,1);
            button.Content=grid;
            if(online || Catalog.NeoBookImage(m) || Catalog.BookImage(m.Pic)!=null)
            {
                var token=active.Token;
                button.Loaded+=async (s,e)=>{
                    if(token.IsCancellationRequested || cover.Source!=null)return;
                    hint.Text="加载中…";
                    var key=ImageKey(m);
                    if(!thumbnails.TryGetValue(key,out var task) || task.IsCompleted && task.Result==null)
                        thumbnails[key]=task=Thumbnail(m,token);
                    var bytes=await task;
                    if(token.IsCancellationRequested)return;
                    cover.Source=Pictures.Safe(bytes,165);
                    hint.Text=cover.Source==null ? "暂无封面" : "";
                };
            }
            return button;
        }

        void EditionChoices(List<MatchItem> editions,bool pending,StackPanel otherSources=null)
        {
            ChoosingBook=true;
            var count=T("",13,Green,true);
            var term=Name(Box(),"筛选豆瓣版本");
            term.MaxLength=80;
            term.ToolTip="输入作者、出版社、译者、年份或 ISBN，可用空格组合";
            var placeholder=T("筛选作者、出版社、译者、年份或 ISBN",12,Muted);
            placeholder.Margin=new Thickness(10,0,0,0);
            placeholder.IsHitTestVisible=false;
            var filter=new Grid();
            filter.Children.Add(term);filter.Children.Add(placeholder);
            var head=Columns("*","Auto");
            At(head,count,0);
            int page=0;
            var rows=V();
            bool filtering=!pending && editions.Count>1;
            var previousPage=Small("‹",null);
            var nextPage=Small("›",null);
            var number=T("",12,Muted);
            previousPage.ToolTip="上一页"; nextPage.ToolTip="下一页";
            Name(previousPage,"上一页版本");Name(nextPage,"下一页版本");
            var nav=H(previousPage,Gap(number,7,0,7),nextPage);
            At(head,nav,1);
            body.Children.Add(Gap(head,0,0,0,6));
            if(filtering)body.Children.Add(Gap(filter,0,0,0,7));
            body.Children.Add(rows);
            var orderByTitle=Catalog.QueryTitle(Catalog.LookupTitle(query),out var year);
            var ordered=Catalog.OrderEditions(editions,orderByTitle,year);
            bool near=editions.All(m=>Catalog.SearchRank(query,m)==1);
            void DrawPage()
            {
                var search=new SearchText(term.Text);
                if(otherSources!=null)otherSources.Visibility=search.Key=="" ? Visibility.Visible : Visibility.Collapsed;
                placeholder.Visibility=term.Text==""?Visibility.Visible:Visibility.Collapsed;
                var hits=search.Key=="" ? ordered : ordered.Where(m=>search.Matches(m.Name,m.Who,m.Publisher,m.Year,m.Translator,m.Isbn,m.Binding)).ToList();
                var pages=Math.Max(1,(hits.Count+EditionPageSize-1)/EditionPageSize);
                page=Math.Max(0,Math.Min(pages-1,page));
                count.Text=(near?"近似名称 · ":"")+"出版版本  ·  "+hits.Count+" 条"+(hits.Any(m=>Catalog.NeoKey(m.Key,"书籍"))?"  ·  版本资料来自 NeoDB":"");
                nav.Visibility=pages>1 && !pending?Visibility.Visible:Visibility.Collapsed;
                previousPage.IsEnabled=page>0;nextPage.IsEnabled=page+1<pages;
                number.Text=(page+1)+" / "+pages;
                rows.Children.Clear();
                string last=null;
                foreach(var m in hits.Skip(page*EditionPageSize).Take(EditionPageSize)){
                    var group=Catalog.FamilyId(m);
                    if(group!=last && hits.Any(x=>Catalog.FamilyId(x)!=group)){
                        var first=ordered.First(x=>Catalog.FamilyId(x)==group);
                        rows.Children.Add(Gap(T(first.Name+" · "+(Data.Filled(first.Who)?first.Who:"作者待核对"),12,Muted,true),0,3,0,5));
                    }
                    last=group;
                    rows.Children.Add(Gap(EditionButton(m),0,0,0,6));
                }
                if(hits.Count==0)rows.Children.Add(Gap(T("没有符合条件的版本，试试少填几个字。",12,Muted),0,5,0,10));
                if(!pending && pages>1)
                {
                    var back=Small("上一页",()=>{page--;DrawPage();head.BringIntoView();});
                    var more=Small("下一页",()=>{page++;DrawPage();head.BringIntoView();});
                    back.IsEnabled=page>0;more.IsEnabled=page+1<pages;
                    rows.Children.Add(Ends(back,more));
                }
            }
            previousPage.Click+=(s,e)=>{page--;DrawPage();};
            nextPage.Click+=(s,e)=>{page++;DrawPage();};
            term.TextChanged+=(s,e)=>{page=0;DrawPage();};
            DrawPage();
        }
    }
}
