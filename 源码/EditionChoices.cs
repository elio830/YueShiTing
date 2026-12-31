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
        MatchItem editionHint;
        string editionFilter = "";
        int editionPage;

        TextBox editionTerm;

        internal void SearchBook(Pick pick)
        {
            var seed=Catalog.BookLookupSeed(pick);
            Search(Catalog.LookupTitle(FirstText(seed.ChineseName,seed.Name)),"书籍",seed.Who,true,seed:seed);
        }

        IEnumerable<MatchItem> ShowCollections(IEnumerable<MatchItem> list)
        {
            if(editionHint==null || Catalog.ReferenceKey(query)!=null)return list;
            var collections=Catalog.CollectedBookEditions(Pick.From(editionHint)).Take(3).ToList();
            if(collections.Count==0)return list;
            foreach(var book in collections)
            {
                var label=string.Join("  ·  ",new[]{book.Publisher,book.Year,book.TranslatorCredit,
                    Data.Filled(book.Isbn)?"ISBN "+book.Isbn:null}.Where(Data.Filled));
                var inclusion=book.Binding=="部分收录" ? "部分收录于" : "收录于";
                var note=V(T(inclusion+"《"+book.Name+"》（合集）",14,Green,true),Gap(T(label,12,Muted),0,3),
                    Gap(T("如需记录整本合集，请单独查找。这里保留当前作品的记录与评分。",12,Muted),0,3));
                if(Data.Link(book.Page))note.Children.Add(Gap(Small("查看合集资料 ↗",()=>Browse(owner,book.Page)),0,4));
                body.Children.Add(Gap(Card(note,Tint("书籍"),12,null),0,0,0,9));
            }
            // A collected volume must not masquerade as a standalone translation.
            return list.Where(m=>!collections.Any(c=>Catalog.SameBookEdition(c,m) ||
                Catalog.EditionIsbn(c.Isbn) is string isbn && isbn==Catalog.EditionIsbn(m.Isbn)));
        }

        string EditionStatus(IEnumerable<MatchItem> items)
        {
            if(Catalog.QueryIsbn(query)!=null)return "按 ISBN 核对书名、作者和出版信息。";
            if(Catalog.BookWorkDirectory(editionHint))
                return "按出版社、译者或 ISBN 选版。原作年份与译本出版年可能不同。";
            var year=editionHint?.Year;
            if(Data.Filled(year) && !items.Any(m=>m.Year==year && Catalog.QueryExact(m,query)))
                return $"原条目标注{year}年，当前未找到同名同年版。请核对出版社或用 ISBN 查找。";
            return "按封面、出版社和年份选版，也可以直接查 ISBN。";
        }

        void SearchAgain(MatchItem seed)
        {
            if(matching!=null && seed==null)return;
            if(seed?.Kind=="书籍" && Catalog.QueryIsbn(query)!=null)
                Buttons(Small("返回书名检索",()=>Search(Catalog.LookupTitle(FirstText(seed.ChineseName,seed.Name)),
                    seed.Kind,seed.Who,true,seed:seed)),Small("重新查找",()=>Search(query,kind,creator,true,seed:seed)));
            else Buttons(Small("重新查找",()=>Search(query,kind,creator,true,seed:seed)));
        }

        // Starting from the selected subject also works for homonyms and ISBN searches.
        internal void SwitchEdition()=>ChooseBook(Current?.Item);
        internal bool ChoosingBook { get; private set; }
        internal async void ChooseBook(MatchItem selected)
        {
            if(!Catalog.EditionCandidate(selected)){ Search(query,kind,creator,true,seed:selected?.Kind=="书籍"?selected:null);return; }
            editionHint=selected;
            editionFilter=""; editionPage=0;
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
            var title=Catalog.LookupTitle(FirstText(Catalog.BookTitle(Pick.From(selected)),FirstText(selected.ChineseName,selected.Name)));
            if(rows.Count<=1)
            {
                Search(title,"书籍",selected.Who,true,seed:selected);
                return;
            }
            Working=false;
            heading.Text="选书的版本";
            query=title; kind="书籍";
            Picked=null;Current=null;
            status.Text=EditionStatus(rows);
            body.Children.Clear();
            EditionChoices(ShowCollections(rows).ToList(),false);
            Buttons(Small("按书名重搜",()=>Search(title,"书籍",selected.Who,true,seed:selected)));
        }

        const int EditionPageSize=6;
        readonly SemaphoreSlim imageSlots=new SemaphoreSlim(3);
        readonly Dictionary<string,Task<byte[]>> thumbnails=new Dictionary<string,Task<byte[]>>();
        static string ImageKey(MatchItem m)=>Catalog.EditionId(m)+"|"+m.Pic+"|"+m.Isbn;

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
                try { return await Task.Run(()=>Catalog.PublicationThumbnail(m,online,token),token); }
                finally { imageSlots.Release(); }
            }
            catch { return null; }
        }

        Button EditionButton(MatchItem m)
        {
            var label=string.Join("  ·  ",new[]{m.Publisher,m.Year,m.Binding}.Where(Data.Filled));
            var author=string.Join("  /  ",new[]{m.Who,m.TranslatorCredit}.Where(Data.Filled));
            var title=ChineseTitles.Chinese(m.Name) ? m.Name : ChineseTitles.Caption(Pick.From(m));
            var button=Btn("选择 "+title+" "+label+" "+author+" "+m.Isbn,()=>{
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
            var source=Catalog.EditionSource(m);
            if(!Catalog.BookWorkDirectory(editionHint) && Data.Filled(editionHint?.Year) && editionHint.Year==m.Year)source+=" · 同年";
            var detail=V(Ends(T(title,14,Ink,true),Gap(T(source+"  ›",12,Rust,true),5)),
                Gap(T(Data.Filled(label)?label:"出版信息待核对",13,Green,true),0,3));
            if(title!=m.Name)detail.Children.Add(Gap(T("此版书名  ·  "+m.Name,12,Muted),0,3));
            if(Data.Filled(author))detail.Children.Add(Gap(T(author,12,Muted),0,3));
            if(Data.Filled(m.Isbn))detail.Children.Add(Gap(T("ISBN "+m.Isbn,11,Muted),0,3));
            detail.VerticalAlignment=VerticalAlignment.Center;
            At(grid,detail,1);
            button.Content=grid;
            if(online || Catalog.NeoBookImage(m) || Catalog.BookImage(m.Pic)!=null)
            {
                var token=active.Token;
                var ready=editionGate;
                button.Loaded+=async (s,e)=>{
                    // A cached book can appear while a title is still being typed.
                    // Its remote cover must obey the same delay and cancellation.
                    await ready;
                    if(token.IsCancellationRequested || !button.IsLoaded || cover.Source!=null)return;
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

        // The list filters locally. Only explicit submission of a valid ISBN starts a new lookup.
        FrameworkElement EditionInput(TextBox term)
        {
            term.MaxLength=100;
            term.ToolTip="空格组合作者、出版社、译者、年份。输入完整 ISBN 可按回车查询。";
            var placeholder=T("筛选作者、出版社、译者、年份或 ISBN",12,Muted);
            placeholder.VerticalAlignment=VerticalAlignment.Center;
            placeholder.Margin=new Thickness(10,0,4,0);
            placeholder.TextWrapping=TextWrapping.NoWrap;
            placeholder.TextTrimming=TextTrimming.CharacterEllipsis;
            placeholder.IsHitTestVisible=false;
            var filter=new Grid();
            filter.Children.Add(term);filter.Children.Add(placeholder);
            var clear=Small("清空",()=>{term.Clear();term.Focus();});
            var find=Small("查 ISBN",()=>{
                var isbn=Catalog.QueryIsbn(term.Text);
                if(isbn!=null)Search(isbn,"书籍",creator,true,seed:editionHint);
            });
            find.ToolTip="输入完整的 ISBN-10 或 ISBN-13，按编号查询这个版本。";
            ToolTipService.SetShowOnDisabled(find,true);
            void Update()
            {
                editionFilter=term.Text;
                placeholder.Visibility=term.Text==""?Visibility.Visible:Visibility.Collapsed;
                clear.Visibility=term.Text==""?Visibility.Collapsed:Visibility.Visible;
                find.IsEnabled=Catalog.QueryIsbn(term.Text)!=null;
            }
            term.TextChanged+=(o,e)=>Update();
            term.PreviewKeyDown+=(o,e)=>{
                if(e.Key==System.Windows.Input.Key.Enter && find.IsEnabled)
                {
                    e.Handled=true;
                    find.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,find));
                }
            };
            Update();
            return Ends(filter,H(Gap(clear,5),Gap(find,5)));
        }

        void EditionChoices(List<MatchItem> editions,bool pending,StackPanel otherSources=null)
        {
            ChoosingBook=true;
            var count=T("",13,Green,true);
            var term=Name(Box(editionFilter),"筛选出版版本");
            var head=Columns("*","Auto");
            At(head,count,0);
            int page=editionPage;
            var rows=V();
            bool filtering=!pending || editions.Count>1 || editionHint!=null || Data.Filled(editionFilter);
            editionTerm=filtering ? term : null;
            var previousPage=Small("‹",null);
            var nextPage=Small("›",null);
            var number=T("",12,Muted);
            previousPage.ToolTip="上一页"; nextPage.ToolTip="下一页";
            Name(previousPage,"上一页版本");Name(nextPage,"下一页版本");
            var nav=H(previousPage,Gap(number,7,0,7),nextPage);
            At(head,nav,1);
            body.Children.Add(Gap(head,0,0,0,6));
            if(filtering)body.Children.Add(Gap(EditionInput(term),0,0,0,7));
            body.Children.Add(rows);
            var orderByTitle=Catalog.QueryTitle(Catalog.LookupTitle(query),out var year);
            var ordered=Catalog.OrderEditions(editions,orderByTitle,year,editionHint);
            bool near=editions.Count>0 && Catalog.ReferenceKey(query)==null && editions.All(m=>Catalog.SearchRank(query,m)==1);
            void DrawPage()
            {
                var search=new SearchText(term.Text);
                var isbn=Catalog.QueryIsbn(term.Text);
                if(otherSources!=null)otherSources.Visibility=search.Key=="" ? Visibility.Visible : Visibility.Collapsed;
                var hits=search.Key=="" ? ordered : ordered.Where(m=>isbn!=null ? Catalog.EditionIsbn(m.Isbn)==isbn :
                    search.Matches(m.Name,m.ChineseName,m.Original,m.Who,m.Publisher,m.Year,m.Translator,
                        m.Isbn,m.Binding,Catalog.EditionSource(m))).ToList();
                var pages=Math.Max(1,(hits.Count+EditionPageSize-1)/EditionPageSize);
                page=Math.Max(0,Math.Min(pages-1,page));
                editionPage=page;
                count.Text=(near?"近似名称 · ":"")+"出版版本  ·  "+(search.Key=="" ? hits.Count.ToString() : hits.Count+" / "+ordered.Count)+" 条";
                nav.Visibility=pages>1?Visibility.Visible:Visibility.Collapsed;
                previousPage.IsEnabled=page>0;nextPage.IsEnabled=page+1<pages;
                number.Text=(page+1)+" / "+pages;
                rows.Children.Clear();
                foreach(var m in hits.Skip(page*EditionPageSize).Take(EditionPageSize)){
                    rows.Children.Add(Gap(EditionButton(m),0,0,0,6));
                }
                if(hits.Count==0)rows.Children.Add(Gap(T(isbn!=null ? "当前列表没有这个 ISBN，点击“查 ISBN”继续查找。" :
                    ordered.Count==0 ? "可输入完整 ISBN 查找版本，或选择下方其他条目。" :
                    "没有符合条件的版本，试试少填几个字。",12,Muted),0,5,0,10));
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
