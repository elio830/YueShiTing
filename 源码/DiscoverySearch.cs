using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        internal static Button CreatorButton(string raw,string kind,Action<string> choose)
        {
            var names=Catalog.Byline(raw,kind).Select(c=>c.Heading).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(names.Length==0)return null;
            if(names.Length==1)return Small("探索创作者",()=>choose(names[0]));
            var button=Small("探索创作者",null);
            var menu=new ContextMenu { PlacementTarget=button, MaxHeight=360, MaxWidth=420,
                Placement=System.Windows.Controls.Primitives.PlacementMode.Top };
            foreach(var name in names)
            {
                var text=new TextBlock { Text=name, MaxWidth=340, TextTrimming=TextTrimming.CharacterEllipsis };
                var item=Name(new MenuItem { Header=text, ToolTip=name },name);
                item.Click+=(s,e)=>choose(name);
                menu.Items.Add(item);
            }
            button.ContextMenu=menu;
            button.ToolTip="选择要查看的创作者（"+names.Length+"位）";
            button.Click+=(s,e)=>menu.IsOpen=true;
            return button;
        }

        void DiscoveryCreator(string kind, string who)
        {
            searchMode = "创作者";
            searchKind = kind;
            searchText = who;
            SearchPage(true);
        }

        static TextBlock DirectoryLine(TextBlock t)
        {
            t.TextWrapping = TextWrapping.NoWrap;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.ToolTip = t.Text;
            return t;
        }

        static Grid DirectoryInput(TextBox input, string placeholder)
        {
            var field = new Grid();
            field.Children.Add(input);
            input.Padding = new Thickness(32, 5, 8, 5);
            var icon = Icon("search", Muted, 14);
            icon.HorizontalAlignment = HorizontalAlignment.Left;
            icon.IsHitTestVisible = false;
            field.Children.Add(Gap(icon, 10));
            var hint = DirectoryLine(T(placeholder, 12, Muted));
            hint.IsHitTestVisible = false;
            field.Children.Add(Gap(hint, 33, 0, 5));
            void Update() => hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.TextChanged += (o,e) => Update();
            input.PreviewKeyDown += (o,e) =>
            {
                if (e.Key == Key.Escape && input.Text.Length > 0) { e.Handled = true; input.Clear(); }
            };
            Update();
            return field;
        }

        static Button LimitedAction(Button action)
        {
            var text = (string)action.Content;
            action.MaxWidth = 183;
            action.ToolTip = text;
            action.Content = DirectoryLine(T(text,12));
            return action;
        }

        // A Wikidata ID can identify either a creator or a work. In combined search,
        // only route to a person automatically when the local directory confirms it.
        static List<CreatorHit> CreatorMatches(string text, string mode, string category, out string id, out string medium)
        {
            if (!Catalog.TryCreatorReference(text,out id,out medium)) return null;
            var people = Catalog.LocalCreatorReference(text,medium ?? category);
            if (medium!=null || mode=="创作者" || !Data.Filled(Catalog.ReferenceKey(text))) return people;
            return mode=="综合" && people.Count>0 ? people : null;
        }

        internal static bool ValidSearchLength(string text) => text.Length>0 &&
            (text.Length<=160 || text.Length<=2048 && Catalog.ReferenceInput(text));

        Button ManualRecord(string category, string title, string by)
        {
            var button = Small(Data.Filled(by) ? "手动补录作品" : "手动记录", () =>
            {
                var work = new Work { Kind=category ?? kind ?? Data.Kinds[0],
                    Title=Catalog.ReferenceInput(title) ? "" : title ?? "",
                    Creator=Catalog.ReferenceInput(by) ? "" : by ?? "", Date="", RecordedAt=Experience.Now };
                Forms.WorkEdit(this,work,true,w => {
                    SaveWork(w,false);
                    term = "";
                    typeFilter = WorkTypes.All;
                    ShowHome();
                });
            });
            button.ToolTip = "可以修改类别和署名。只填作品名即可保存，无需评分。";
            return button;
        }

        static string CreditInfo(CreatorHit h)
        {
            string info = h.LocalOnly ? h.Info : Catalog.AuthorInfo(h);
            if (!Data.Filled(info)) return null;
            string role = CreditRole(h.Kind) + " · ";
            if (info.StartsWith(role)) info = info.Substring(role.Length);
            int sample = info.IndexOf(" · 《",StringComparison.Ordinal);
            return sample>0 ? info.Substring(0,sample) : info;
        }

        static string CreditRole(string kind) => kind == "书籍" ? "作者" : kind == "影视" ? "导演" : "音乐人";

        // Personal credits stay in this window. Never add them to the shared people or search indexes.
        static List<CreatorHit> PersonalCredits(Work[] works, SearchText query, string kind, CancellationToken token)
        {
            var found = new Dictionary<string,CreatorHit>();
            var credits = works.Where(w=>(kind==null || w.Kind==kind) && !WorkTypes.IsMusical(w))
                .GroupBy(w=>new { w.Kind, Creator=Catalog.WrittenCredit(w) });
            foreach (var group in credits)
            {
                token.ThrowIfCancellationRequested();
                var w = group.Key;
                foreach (var credit in Catalog.Byline(w.Creator,w.Kind))
                {
                    var names = credit.Forms;
                    var keys = credit.Keys;
                    if (keys.Length == 0 || query.Rank(keys) == 0 && query.Near(keys) == 0) continue;
                    var known = Catalog.SignedCreator(w.Kind,credit);
                    IEnumerable<Work> examples = group;
                    if (known==null && Journal.PersonalCredits.NeedsBook(credit))
                    {
                        // A shared romanization can include both a verified author's
                        // books and unrelated records. Keep the latter as a local choice.
                        var unknown = new List<Work>(3);
                        string author = w.Kind + "|" + credit.Person.Id;
                        foreach (var book in group)
                        {
                            token.ThrowIfCancellationRequested();
                            if (Journal.PersonalCredits.BookMatches(book,credit)) found[author] = credit.Person;
                            else if (unknown.Count < 3) unknown.Add(book);
                            if (unknown.Count==3 && found.ContainsKey(author)) break;
                        }
                        if (unknown.Count==0) continue;
                        examples = unknown;
                    }
                    var key = w.Kind + "|" + (known?.Id ?? keys.Last());
                    if (!found.TryGetValue(key, out var h))
                    {
                        h = known ?? new CreatorHit { Kind=w.Kind, Name=names[0], Original=names.Length>1?names[1]:null,
                            Aliases=names, LocalOnly=true, DirectCredits=new List<Pick>(),
                            Info=Journal.PersonalCredits.NeedsBook(credit)?"我的作品库 · 外文署名待核对":"我的作品库 · 按署名匹配" };
                        found.Add(key,h);
                    }
                    if (h.LocalOnly && h.Id==null && h.DirectCredits!=null)
                        h.DirectCredits.AddRange(examples.Take(3-h.DirectCredits.Count).Select(Pick.From));
                }
            }
            return found.Values.OrderByDescending(h=>Catalog.PersonRank(query,h)).Take(12).ToList();
        }

        // Take a stable snapshot on the dispatcher. No window, live list or UI objects on the worker.
        Task<(List<CreatorHit> local,List<CreatorHit> personal)> LocalPeople(string term, SearchText query,
            string kind, CancellationToken token)
        {
            var works = lib.Works.ToArray();
            return Task.Run(()=>{
                var local = Catalog.LocalCreators(term,kind,token);
                token.ThrowIfCancellationRequested();
                return (local, PersonalCredits(works,query,kind,token));
            },token);
        }

        static IEnumerable<CreatorHit> PeopleResults(SearchText query, List<CreatorHit> local, List<CreatorHit> personal,
            IEnumerable<CreatorHit> remote = null)
        {
            var people = new List<CreatorHit>();
            foreach (var h in (remote ?? Enumerable.Empty<CreatorHit>()).Concat(local))
                if (!people.Any(x=>Catalog.SamePerson(x,h))) people.Add(h);
            foreach (var h in personal)
                if (!people.Any(x=>x.Kind == h.Kind && !x.ByTitle && (h.Id != null ? Catalog.SamePerson(h,x) : x.LocalOnly && Catalog.MatchesCreator(x,h.Name))))
                    people.Add(h);
            return Catalog.MarkNamesakes(people).OrderByDescending(h=>Catalog.PersonRank(query,h))
                .ThenByDescending(h=>h.LocalOnly && h.Id==null);
        }

        void FocusLookup(TextBox field)
        {
            if (!field.Focus())
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(()=>
                {
                    if (field.IsVisible && !page.IsKeyboardFocusWithin) field.Focus();
                }));
        }

        static void NavigatePeople(StackPanel list, TextBox field = null, StackPanel before = null, StackPanel after = null)
        {
            list.PreviewKeyDown += (o,e) =>
            {
                if (Keyboard.Modifiers!=ModifierKeys.None) return;
                if (e.Key==Key.Escape && field!=null) { e.Handled=true; field.Focus(); return; }
                if (e.Key!=Key.Up && e.Key!=Key.Down) return;
                var buttons = new[]{before,list,after}.Where(panel=>panel!=null)
                    .SelectMany(panel=>panel.Children.OfType<Button>()).Where(b=>b.Tag is CreatorHit || b.Tag is MatchItem).ToList();
                int index = buttons.IndexOf(e.Source as Button);
                if (index<0) return;
                int next = index + (e.Key==Key.Up?-1:1);
                if (next<0 && field!=null) { e.Handled=true; field.Focus(); }
                else if (next>=0 && next<buttons.Count) { e.Handled=true; buttons[next].Focus(); }
            };
        }

        static void RestorePersonFocus(Panel choices, CreatorHit selected)
        {
            if (selected!=null) choices.Children.OfType<Button>()
                .FirstOrDefault(b=>b.Tag is CreatorHit h && Catalog.SamePerson(h,selected))?.Focus();
        }

        static string[] PreviewTitles(CreatorHit h) => Catalog.CreatorPreview(h)
            .Select(x=>Data.Filled(x.Local)?x.Local:x.Title).Where(Data.Filled).ToArray();

        async Task AddCreatorPreview(Panel lines, CreatorHit h, CancellationToken token)
        {
            try
            {
                var titles = await Task.Run(()=>PreviewTitles(h),token);
                if (!token.IsCancellationRequested && titles.Length>0)
                    lines.Children.Add(Gap(DirectoryLine(T(string.Join("   /   ",titles),13,GreenText)),0,4));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception) { /* An optional preview must not hide a usable person link. */ }
        }

        Button PersonButton(CreatorHit h, SearchText query, DockPanel host, ScrollViewer scroll,
            Action prepare=null, Action resumed=null, bool compact=false, bool example=false)
        {
            var (primary, secondary) = CreatorNamesForDisplay(h);
            var button = Btn(primary, null);
            button.Tag = h;
            button.Click += (o,e) =>
            {
                prepare?.Invoke();
                double offset = scroll.VerticalOffset;
                CreatorPage(h,()=>
                {
                    // Return to the exact candidate list, without submitting the user's search again.
                    StopDiscovery();
                    discovering = true;
                    discoveryJobs = new CancellationTokenSource();
                    Sidebar();
                    resumed?.Invoke();
                    page.Content = host;
                    host.UpdateLayout();
                    button.Focus();
                    scroll.ScrollToVerticalOffset(offset);
                });
            };
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Background = B(White);
            button.Padding = new Thickness(14,11,14,11);
            var role = Card(T(CreditRole(h.Kind),12,Accent(h.Kind),true),Tint(h.Kind),8,null);
            role.VerticalAlignment = VerticalAlignment.Center;
            var lines = V(DirectoryLine(T(primary,16,Ink,true)));
            string info = string.Join(" · ",new[]{secondary,CreditInfo(h)}.Where(Data.Filled).Distinct());
            if (h.Ambiguous && Data.Filled(h.Id)) info = string.Join(" · ",new[]{info,h.Id}.Where(Data.Filled));
            System.Windows.Automation.AutomationProperties.SetHelpText(button,
                string.Join(" · ",new[]{CreditRole(h.Kind),info}.Where(Data.Filled)));
            if (Data.Filled(info)) lines.Children.Add(Gap(DirectoryLine(T(info,12,Muted)),0,2));
            // The header already contains vetted example titles. Opening the empty
            // search page should not materialize the entire work and album directories.
            int sample = example ? (h.Info ?? "").IndexOf(" · 《",StringComparison.Ordinal) : -1;
            if (sample>=0) lines.Children.Add(Gap(DirectoryLine(T(h.Info.Substring(sample+3),13,GreenText)),0,4));
            else if (!compact) _ = AddCreatorPreview(lines,h,discoveryJobs.Token);
            var action = h.Ambiguous ? T("同名 · 核对 ›",12,Rust) :
                Catalog.PersonRank(query,h)==1 ? T("近似姓名 · 核对 ›",12,Rust) : T("查看作品  ›",13,GreenText,true);
            var row = Columns("Auto","*","Auto");
            At(row,role,0);
            At(row,Gap(lines,13,0,10),1);
            At(row,action,2);
            button.Content=row;
            return Gap(button,0,0,0,6);
        }

        Button WorkSuggestion(MatchItem item, Action prepare, DockPanel host, ScrollViewer scroll)
        {
            var pick=Pick.From(item);
            var button=Btn(pick.Display,null);
            button.Tag=item;
            button.Click+=(sender,args)=>{
                prepare();
                double offset=scroll.VerticalOffset;
                Preview(pick,()=>{
                    page.Content=host;
                    host.UpdateLayout();
                    button.Focus();
                    scroll.ScrollToVerticalOffset(offset);
                });
            };
            button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
            button.Background=B(White);
            button.Padding=new Thickness(14,9,14,9);
            var row=Columns("Auto","*","Auto");
            var label=Card(T(item.Kind,12,Accent(item.Kind),true),Tint(item.Kind),8,null);
            label.VerticalAlignment=VerticalAlignment.Center;
            At(row,label,0);
            var lines=V(DirectoryLine(T(pick.Display,16,Ink,true)));
            var description=string.Join(" · ",new[]{item.Line,Catalog.SourceLabel(item)}.Where(Data.Filled));
            if(Data.Filled(description))lines.Children.Add(DirectoryLine(T(description,12,Muted)));
            At(row,Gap(lines,13,0,10),1);
            At(row,T("查看资料  ›",13,GreenText,true),2);
            button.Content=row;
            button.ToolTip=string.Join("\n",new[]{item.Name,description}.Where(Data.Filled));
            return Gap(button,0,0,0,6);
        }

        internal void SearchPage(bool go = false)
        {
            var net = online && !PublicOptions.Offline;
            var p = DiscoverFrame("搜作品与创作者", net ? "输入时只查本地。点选作品查看资料，按回车搜索全部来源。" :
                "离线搜索作品库、本地目录和已收录的榜单。", 0);
            var mode = Name(Combo(new[] { "综合", "作品", "创作者" }, searchMode),"搜索对象");
            mode.ToolTip = "综合模式下，输入已确认的人名直接看作品目录，其他关键词按作品查找。";
            var cls = Name(Combo(new[] { "全部", "影视", "书籍", "音乐" }, searchKind),"搜索类别");
            var input = Name(Box(searchText), "发现搜索关键词");
            input.MinHeight = 38;
            input.ToolTip = "支持作品名、创作者姓名、ISBN 和目录链接。↓ 选择候选，回车查看，Esc 清空。";
            p.Tag = input;
            var box = V();
            var sc = Scroll(box);
            var workMatches = V();
            var results = V();
            box.Children.Add(workMatches);
            box.Children.Add(results);

            void Start(string role = null)
            {
                searchText = input.Text.Trim();
                if (!Data.Filled(searchText) && role != null)
                {
                    mode.SelectedItem = "创作者";
                    cls.SelectedItem = role;
                    input.Focus();
                    return;
                }
                if (!ValidSearchLength(searchText))
                {
                    Notify("请输入 1–160 个字的作品名或创作者姓名。");
                    return;
                }
                if (Catalog.ReferenceInput(searchText) && !Catalog.TryCreatorReference(searchText,out _,out _)) role = null;
                searchMode = Val(mode);
                searchKind = Val(cls);
                RunSearch(searchText, role == null ? searchMode : "创作者", role ?? (searchKind == "全部" ? null : searchKind));
            }
            var controls = H(Gap(mode,8), Gap(cls,6), Gap(Btn("搜索", () => Start(), true),8));
            DockTop(p, Gap(Ends(DirectoryInput(input,"作品名、人名、链接或编号"), controls),0,0,0,8));
            DockTop(p, Gap(Wrap(Gap(T("按署名查作品",12,Muted),0,0,6),
                Small("查作者",()=>Start("书籍")), Small("查导演",()=>Start("影视")), Small("查音乐人",()=>Start("音乐"))),0,0,0,10));
            var examples = V(Gap(T("从一位创作者开始",14,Ink,true),0,10,0,9));
            bool showingExamples = false;
            async Task Examples()
            {
                if (showingExamples) return;
                var t = discoveryJobs.Token;
                showingExamples = true;
                try
                {
                    var names = new[]{"莱姆","王家卫","万能青年旅店"};
                    var suggested = await Task.Run(()=>names.Select(Catalog.KnownCreator).Where(h=>h!=null).ToList(),t);
                    if (t.IsCancellationRequested || input.Text.Length>0) return;
                    foreach (var h in suggested)
                    {
                        var link = PersonButton(h,new SearchText(h.Name),p,sc,()=>{
                            searchText=h.Name;searchMode="创作者";searchKind=h.Kind;
                        },example:true);
                        examples.Children.Add(link);
                    }
                }
                catch (Exception) when (t.IsCancellationRequested) { }
                catch { examples.Children.Add(T("输入中文译名、原文或常用别名查找作品。",13,Muted)); }
                finally { showingExamples=false; }
            }
            box.Children.Add(examples);
            NavigatePeople(workMatches,input,after:results);
            NavigatePeople(results,input,before:workMatches);
            NavigatePeople(examples,input);
            p.Children.Add(sc);

            CancellationTokenSource suggestions = null;
            async void SuggestPeople()
            {
                if (page.Content!=p || discoveryJobs==null) return;
                suggestions?.Cancel();
                workMatches.Children.Clear();
                results.Children.Clear();
                sc.ScrollToTop();
                string term = input.Text.Trim(), kind = Val(cls)=="全部" ? null : Val(cls);
                examples.Visibility = term.Length==0 ? Visibility.Visible : Visibility.Collapsed;
                if (term.Length==0)
                {
                    if (examples.Children.Count==1) _=Examples();
                    return;
                }
                if (!ValidSearchLength(term)) return;
                void Prepare()
                {
                    searchText = term;
                    searchKind = Val(cls);
                    searchMode = Val(mode);
                }
                var identified = CreatorMatches(term,Val(mode),kind,out var id,out var medium);
                if (identified!=null)
                {
                    string caption = medium==null ? "创作者" : CreditRole(medium);
                    string text = identified.Count>0 ? caption+"编号匹配 · "+id :
                        net ? "按回车核对"+caption+"编号，链接附带的参数会被忽略。" : "本地未收录此"+caption+"编号。可改用姓名查找。";
                    results.Children.Add(Gap(T(text,13,Muted),0,1,0,7));
                    foreach (var h in identified)
                        results.Children.Add(PersonButton(h,new SearchText(h.Name),p,sc,Prepare));
                    return;
                }
                bool reference=Catalog.ReferenceInput(term);
                if(reference && Catalog.ReferenceKey(term)=="")
                {
                    results.Children.Add(T("暂不支持这个链接或编号。可改用作品名和创作者查找。",13,Muted));
                    return;
                }
                bool worksOnly=reference || Val(mode)=="作品" || Val(mode)!="创作者" && SearchText.ExplicitWork(term);
                var query = new SearchText(worksOnly ? term : Catalog.PersonQuery(term));
                if (!reference && query.Key.Length == 0) return;
                var known = worksOnly ? null : Catalog.KnownCreator(Catalog.PersonQuery(term),kind);
                if (known!=null)
                    results.Children.Add(PersonButton(known,query,p,sc,Prepare,compact:true));
                if(reference)results.Children.Add(T(Data.Filled(id) ? "按回车查作品编号。若是人物，请选择「创作者」后搜索。" :
                    "按回车核对作品链接或编号，只显示准确匹配。",13,Muted));
                var active = suggestions = CancellationTokenSource.CreateLinkedTokenSource(discoveryJobs.Token);
                var t = active.Token;
                try
                {
                    await Task.Delay(80,t);
                    // Suggestions are never submitted to the network. Keep creator
                    // lookup independent so a cold title index cannot delay names.
                    async Task Titles()
                    {
                        if(!worksOnly && (Val(mode)=="创作者" || known!=null))return;
                        var items=await Task.Run(()=>Catalog.LocalSearch(term,kind,token:t)
                            .Where(m=>reference || Catalog.SearchRank(term,m)>=(worksOnly ? 2 : 4))
                            .Take(worksOnly ? 6 : 3).ToList(),t);
                        if(t.IsCancellationRequested || page.Content!=p)return;
                        if(items.Count==0)
                        {
                            if(worksOnly && !reference)workMatches.Children.Add(T(net ?
                                "本地未命中，按回车搜索在线目录。" : "本地未命中。按回车查作品库，或试试其他译名。",13,Muted));
                            return;
                        }
                        workMatches.Children.Add(Gap(T("本地作品",13,Muted),0,0,0,7));
                        foreach(var item in items)workMatches.Children.Add(WorkSuggestion(item,Prepare,p,sc));
                    }
                    async Task Names()
                    {
                        if(worksOnly)return;
                        var hits=await LocalPeople(term,query,kind,t);
                        if(t.IsCancellationRequested || page.Content!=p)return;
                        var people = PeopleResults(query,hits.local,hits.personal).Take(7).ToList();
                        var selected = results.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.Tag as CreatorHit : null;
                        results.Children.Clear();
                        if (people.Count>0) results.Children.Add(Gap(T("本地创作者",13,Muted),0,0,0,7));
                        foreach (var h in people.Take(6)) results.Children.Add(PersonButton(h,query,p,sc,Prepare));
                        RestorePersonFocus(results,selected);
                        if (people.Count>6)
                            results.Children.Add(Wrap(Small("查看更多创作者",()=>{mode.SelectedItem="创作者";Start();})));
                    }
                    await Task.WhenAll(Titles(),Names());
                    if(t.IsCancellationRequested || page.Content!=p)return;
                    if (!worksOnly && results.Children.Count==0 && workMatches.Children.Count==0)
                        results.Children.Add(T(Val(mode)=="创作者" ? (net ? "本地未命中。按回车联网查找这位创作者。" : "本地未命中。可试全名、原文或切换类别。") :
                            (net ? "按回车联网查作品。若是人名，请点上方的「查作者」「查导演」或「查音乐人」。" :
                            "按回车查作品。找人时也可以选择上面的署名类别。"),13,Muted));
                }
                catch (Exception) when (t.IsCancellationRequested) { }
                catch { results.Children.Add(T("暂时无法显示本地建议，仍可以提交搜索。",13,Muted)); }
                finally
                {
                    if (suggestions==active) suggestions=null;
                    active.Dispose();
                }
            }
            input.PreviewKeyDown += (o,e) =>
            {
                if (e.Key==Key.Enter) { e.Handled=true; Start(); }
                var choices = examples.Visibility==Visibility.Visible ? examples : workMatches.Children.OfType<Button>().Any() ? workMatches : results;
                if (e.Key==Key.Down && choices.Children.OfType<Button>().FirstOrDefault() is Button first)
                { e.Handled=true; first.Focus(); }
            };
            input.TextChanged += (o,e)=>SuggestPeople();
            cls.SelectionChanged += (o,e)=>SuggestPeople();
            mode.SelectionChanged += (o,e)=>SuggestPeople();
            if (go) Start();
            else { SuggestPeople(); FocusLookup(input); input.SelectAll(); }
            // Prioritize the first layout and keyboard focus. A submitted search
            // owns its own work and need not compete with a speculative full index.
            if(!go && searchMode!="创作者")IdleWarmup();
            async void IdleWarmup()
            {
                var token=discoveryJobs.Token;
                try
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
                    await Task.Delay(120,token);
                    if(!token.IsCancellationRequested && page.Content==p && input.Text.Length==0 && Val(mode)!="创作者")
                        Catalog.WarmSearch(Val(cls)=="全部"?null:Val(cls));
                }
                catch(OperationCanceledException) when(token.IsCancellationRequested) { }
            }
        }

        void RunSearch(string q,string mode,string k)=>FindResults(q,mode,k,false);
        async void FindResults(string q,string mode,string k,bool allCandidates,Action returnToWorks=null)
        {
            var referenceKey = Catalog.ReferenceKey(q);
            var identified = CreatorMatches(q,mode,k,out var id,out var medium);
            bool reference = referenceKey!=null || identified!=null;
            if (!reference && (mode=="创作者" ? Catalog.SearchKey(Catalog.PersonQuery(q)) : SearchText.TitleKey(q)).Length==0)
            { Notify(mode=="创作者" ? "请输入创作者姓名或人物编号。" : "请输入作品名或创作者姓名。"); return; }
            if (!reference && mode=="综合" && SearchText.ExplicitWork(q))mode="作品";
            if (identified!=null) { mode = "创作者"; k = medium ?? k; }
            else if (reference) mode = "作品";
            bool explicitCreator = Catalog.CreatorQuestionName(q,out var category)!=null;
            if(!reference && mode!="作品" && k==null && explicitCreator)k=category;
            var personQuery = reference ? null : Catalog.PersonQuery(q);
            var person = identified?.Count==1 ? identified[0] : reference ? null : Catalog.KnownCreator(personQuery,k);
            var net = online && !PublicOptions.Offline;
            if (referenceKey=="" && identified==null) net=false;
            bool smart = mode=="综合";
            if (smart)
            {
                bool byName = explicitCreator ||
                    q.Length>personQuery.Length && q.Contains("的") && q.StartsWith(personQuery,StringComparison.Ordinal);
                mode = person!=null || byName ? "创作者" : "作品";
            }
            if (!allCandidates && mode=="创作者" && person != null && (identified!=null || person.Id!="Q51559"))
            {
                CreatorPage(person,returnToWorks);
                return;
            }
            var query = reference ? null : new SearchText(mode=="创作者"?personQuery:q);
            var label = identified!=null ? "按编号查创作者" : reference ? "链接或编号" : q;
            var p = DiscoverFrame(label, mode + "检索   /   " + (k ?? "全部类别"), 0);
            Action leave = returnToWorks ?? (()=>SearchPage());
            var editSearch = Small(returnToWorks==null ? "‹  修改搜索" :
                returnToWorks==BackToTrailList ? "‹  返回足迹明细" : "‹  返回作品列表", leave);
            var actions = Wrap(editSearch);
            if (mode=="创作者" && !reference) actions.Children.Add(Small("按作品名搜",()=>RunSearch(q,"作品",k)));
            if (identified!=null && medium==null && Data.Filled(referenceKey))
                actions.Children.Add(Small("按作品编号查",()=>RunSearch(q,"作品",k)));
            DockTop(p,actions);
            var b = V();
            var sc = Scroll(b);
            p.Children.Add(sc);
            NavigatePeople(b);
            p.KeyDown += (o,e) =>
            {
                if (e.Key==Key.Escape || Keyboard.Modifiers==ModifierKeys.Alt && (e.Key==Key.System?e.SystemKey:e.Key)==Key.Left)
                { e.Handled=true; leave(); }
            };
            editSearch.Focus();
            var t = discoveryJobs.Token;
            try
            {
                if (mode == "作品")
                {
                    b.Children.Add(Gap(T("正在查找本地作品…",13,Muted),0,8));
                    if (smart)
                    {
                        var name = new SearchText(personQuery);
                        var credits = await LocalPeople(q,name,k,t);
                        if (t.IsCancellationRequested) return;
                        if (credits.local.Concat(credits.personal).Any(h=>Catalog.PersonRank(name,h)>=8))
                        {
                            FindResults(q,"创作者",k,true);
                            return;
                        }
                    }
                    var report=new SearchReport();
                    var works = reference ? Array.Empty<Work>() : lib.Works.ToArray();
                    var a = await Task.Run(()=>{
                        var found = referenceKey=="" ? new List<MatchItem>() : Catalog.LocalSearch(q,k,token:t);
                        if (net) report.Seed(q,k,found);
                        var rows = found.Select(Pick.From).ToList();
                        foreach (var work in works)
                        {
                            t.ThrowIfCancellationRequested();
                            if (k!=null && work.Kind!=k) continue;
                            var x = ChineseTitles.For(work);
                            if (Catalog.PickSearchRank(query,x)>0 && !rows.Any(y=>SameChartRecord(x,y,false))) rows.Add(x);
                        }
                        return rows;
                    },t);
                    if (t.IsCancellationRequested) return;
                    RowsPage("作品搜索 · " + label, (k ?? "全部类别") + " · 核对同名作品的年份、类型和创作者。", a,
                        leave, 0, searchTerm:q, creatorHint:person,
                        searchRefresh: net ? (Func<CancellationToken,Action<List<MatchItem>>,Task<List<MatchItem>>>)((ct, first) => Catalog.Search(q,k,ct,first,report)) : null, searchReport:report, searchCategory:k ?? "全部");
                    return;
                }

                var creatorReport = new SearchReport();
                if (identified!=null)
                {
                    var status = T("正在核对创作者编号…",13,Muted);
                    b.Children.Add(Gap(status,0,5,0,10));
                    if (identified.Count==0 && net)
                    {
                        identified = await Task.Run(()=>Catalog.CreatorReference(q,k,t,creatorReport),t);
                        if (t.IsCancellationRequested) return;
                    }
                    if (identified.Count==1 && !allCandidates)
                    {
                        CreatorPage(identified[0],returnToWorks);
                        return;
                    }
                    if (identified.Count>0)
                    {
                        status.Text="编号匹配 · "+id+"   请选择作品类别";
                        foreach (var h in identified)
                            b.Children.Add(PersonButton(h,new SearchText(h.Name),p,sc));
                        return;
                    }
                    status.Text = net ? "暂未确认此创作者编号，可改用创作者姓名查找。" :
                        "本地未收录此创作者编号。可改用姓名，或开启在线目录后重试。";
                    status.Text = id + "  ·  " + status.Text;
                    if (Data.Filled(creatorReport.Note)) b.Children.Add(Gap(T(creatorReport.Note,12,Muted),0,0,0,9));
                    var options = Wrap();
                    if (medium==null && k!=null)
                        options.Children.Add(Gap(Small("查全部类别",()=>FindResults(q,"创作者",null,true,returnToWorks)),0,0,6));
                    options.Children.Add(ManualRecord(k,null,null));
                    b.Children.Add(options);
                    return;
                }
                var personal = new List<CreatorHit>();
                var local = new List<CreatorHit>();
                bool lumet = (k==null || k=="影视") && new[]{"吕美特","卢梅特","魯梅特","鲁迈特","Sidney Lumet"}.Any(s=>query.Matches(s))
                    && Shelves.All.Any(x=>x.Id=="lumet");
                int shown = 12;
                void Draw(List<CreatorHit> hits, string message, bool complete=false)
                {
                    var selected = b.IsKeyboardFocusWithin ? (Keyboard.FocusedElement as Button)?.Tag as CreatorHit : null;
                    b.Children.Clear();
                    if (lumet) b.Children.Add(Gap(Btn("西德尼·吕美特  /  Sidney Lumet   ·   执导长片  ›", () => OpenCreatorSet(Shelves.Lumet)), 0, 0, 0, 8));
                    var people = PeopleResults(query,local,personal,hits).ToList();

                    var status = T(message,13,Muted);
                    if (message!=null) b.Children.Add(Gap(status,0,5,0,9));
                    void Resumed()
                    {
                        if (complete) return;
                        complete = true;
                        status.Text = message = "已保留离开前找到的候选。";
                        actions.Children.Add(Gap(Small("继续查找",()=>FindResults(q,mode,k,allCandidates,returnToWorks)),6));
                    }
                    foreach (var h in people.Take(shown)) b.Children.Add(PersonButton(h,query,p,sc,resumed:Resumed));
                    RestorePersonFocus(b,selected);
                    if (people.Count>shown)
                        b.Children.Add(Wrap(Small("查看更多创作者",()=>{ shown+=12; Draw(hits,message,complete); })));
                    if (complete && !lumet)
                    {
                        var manual = ManualRecord(k,null,personQuery);
                        if (people.Count==0)
                        {
                            var tip = net ? "试试原文全名，或改搜一部已知作品。也可以只记作品名和署名。" :
                                "可改搜作品名，或在「资料来源与关于」开启在线目录后重试。";
                            var alternatives = Wrap(manual);
                            if (k!=null)
                                alternatives.Children.Insert(0,Gap(Small("查全部类别",()=>FindResults(q,mode,null,true,returnToWorks)),0,2,8,2));
                            b.Children.Add(Gap(Card(V(T("没有找到匹配的创作者",15,Ink,true),Gap(T(tip,13,Muted),0,4),Gap(alternatives,0,7))),0,7));
                        }
                        else b.Children.Add(Gap(Wrap(T("没有合适的同名人物？",12,Muted),manual),0,6));
                    }
                }
                Draw(null,"正在查找本地署名…");
                (local,personal) = await LocalPeople(q,query,k,t);
                if (t.IsCancellationRequested) return;
                Draw(null, net ? "正在补查在线人物目录，可以先查看本地结果。" : null, !net);
                if (net)
                {
                    var hits = new List<CreatorHit>();
                    var categories = k==null ? Data.Kinds : new[]{k};
                    var shared = Catalog.PeopleLookup(q,t,creatorReport);
                    int finished = 0;
                    bool incomplete = false;
                    async Task Lookup(string category)
                    {
                        using (var budget = CancellationTokenSource.CreateLinkedTokenSource(t))
                        {
                            budget.CancelAfter(TimeSpan.FromSeconds(16));
                            void Replace(List<CreatorHit> batch)
                            {
                                hits.RemoveAll(h=>h.Kind==category);
                                hits.AddRange(batch);
                            }
                            Task First(List<CreatorHit> batch) => Dispatcher.InvokeAsync(() =>
                            {
                                if (budget.IsCancellationRequested) return;
                                Replace(batch);
                                Draw(hits,"已有在线匹配，正在查询其他来源…");
                            }).Task;
                            try
                            {
                                var batch = await Task.Run(()=>Catalog.Creators(q,category,budget.Token,shared,creatorReport,First),t);
                                if (t.IsCancellationRequested) return;
                                Replace(batch);
                            }
                            catch { t.ThrowIfCancellationRequested(); incomplete=true; }
                            if (++finished<categories.Length && hits.Count>0)
                                Draw(hits,"其他类别仍在查询，可先打开已有结果。");
                        }
                    }
                    await Task.WhenAll(categories.Select(Lookup));
                    if (!t.IsCancellationRequested)
                        Draw(hits,Data.Filled(creatorReport.Note)?creatorReport.Note:incomplete?"部分目录未响应，已保留找到的人物。":null,true);
                }
            }
            catch (Exception) when (t.IsCancellationRequested) { }
            catch (Exception ex)
            {
                b.Children.Add(T("在线目录暂不可用：" + ex.Message, 13, Muted));
                b.Children.Add(Small("重试", () => FindResults(q,mode,k,allCandidates,returnToWorks)));
                if (mode=="作品" && !reference) b.Children.Add(Small("按创作者搜「"+q+"」",()=>RunSearch(q,"创作者",k)));
            }
        }

        static List<Pick> Unique(IEnumerable<Pick> all)
        {
            var a = new List<Pick>();
            foreach (var x in all)
                if (!a.Any(x.Same))
                    a.Add(x);
            return a;
        }

        void OpenCreatorSet(Selection s)
        {
            RowsPage(s.Name, s.Rule, s.Rows.Select(x => x.Value).ToList(), () => SearchPage(), 0, s);
        }

        internal static (string, string) CreatorNamesForDisplay(CreatorHit h)
        {
            string primary = Catalog.CreatorLabel(h);
            string other = new[] { h.Name, h.Original }.FirstOrDefault(n => Data.Filled(n) &&
                !string.Equals(n, primary, StringComparison.OrdinalIgnoreCase));
            return (primary, other);
        }

        static List<Pick> CreatorRows(CreatorHit h,Work[] works,CancellationToken token,out int linked)
        {
            linked = 0;
            if (h.ByTitle) return Data.Copy(h.DirectCredits ?? new List<Pick>());
            var local = h.LocalOnly && h.Id==null ? new List<Pick>() : Catalog.LocalCredits(h);
            token.ThrowIfCancellationRequested();
            if (!TasteData.CanCredit(h)) return local;
            var matched = new PersonalMatches(h, directory:true);
            var personal = new List<Pick>();
            foreach (var work in works)
            {
                token.ThrowIfCancellationRequested();
                if (work.Kind!=h.Kind || WorkTypes.IsMusical(work)) continue;
                var by = Catalog.WrittenCredit(work);
                if (matched.Includes(work, by, out bool confirmed)) personal.Add(Pick.From(work));
                if (confirmed) linked++;
            }
            if (personal.Count==0) return local;
            local.AddRange(Data.Copy(personal));
            return Catalog.OrderCredits(h,Array.Empty<Pick>(),local);
        }

        internal async void CreatorPage(CreatorHit h, Action back=null, TasteView reopenProfile=null)
        {
            var (primary, secondary) = CreatorNamesForDisplay(h);
            var desc = string.Join("   ·   ",new[]{ CreditRole(h.Kind), secondary,
                h.ByReference ? "编号匹配" : null, CreditInfo(h) }.Where(Data.Filled).Distinct());
            Action leave = back ?? (()=>SearchPage());
            var profile = Small("创作者档案", null);
            profile.ToolTip = "核对署名，查看自己的记录、高分和目录中其他作品";
            profile.IsEnabled = false;
            profile.VerticalAlignment = VerticalAlignment.Center;
            var host = DiscoverFrame(primary,desc,0,profile);
            var token = discoveryJobs.Token;
            var label = T("正在整理本地作品…",13,Muted);
            var bar = Wrap(Small(leave==BackToTrailList ? "‹  返回足迹明细" : "‹  返回",leave),Gap(label,12));
            DockTop(host,bar);
            var snapshot = lib;
            var revision = saveRevision;
            var works = snapshot.Works.ToArray();
            try
            {
                // Direct invocations (for example an embedded host before its first
                // message loop) can lack WPF's context even on the owner thread.
                // Return to our dispatcher before capturing the continuation.
                if (!(SynchronizationContext.Current is DispatcherSynchronizationContext))
                {
                    await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Normal);
                    if (token.IsCancellationRequested || page.Content!=host) return;
                }
                var directory = await Task.Run(()=>{
                    var rows = CreatorRows(h,works,token,out var linked);
                    token.ThrowIfCancellationRequested();
                    return (rows,linked,index:new RecordedWorks(works));
                },token);
                if (token.IsCancellationRequested || page.Content!=host) return;
                if (ReferenceEquals(snapshot,lib))
                {
                    recordedLibrary = snapshot;
                    recordedWorks = directory.index;
                }
                host.Children.Remove(bar);
                RowsPage(primary,desc,directory.rows,leave,0,creator:h,preparedPage:host,
                    position:reopenProfile?.Position,profileButton:profile);
                profile.IsEnabled = true;
                BindCreatorCount(profile, h, directory.linked, revision, token);
                if (reopenProfile != null && !token.IsCancellationRequested && page.Content == host)
                    OpenTaste(reopenProfile, h, directory.rows, back);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested || page.Content!=host) return;
                System.Diagnostics.Trace.TraceWarning("作品目录 " + ex.GetType().Name);
                label.Text = "本次未能整理作品，可以重试。";
                bar.Children.Add(Gap(Small("重试",()=>CreatorPage(h,back)),10));
                if (!host.Children.Contains(bar)) DockTop(host,bar);
            }
        }
    }
}
