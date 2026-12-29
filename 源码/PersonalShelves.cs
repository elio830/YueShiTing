using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        void ShelfPicker(Work item)
        {
            var name=Name(Box(""),"新选集名称");
            name.MaxLength=40;
            var checks=new Dictionary<string,CheckBox>();
            var win=new Editor(this,"加入私人选集","《"+item.Title+"》可以同时放进多个选集。选集仅随私人备份保存。",()=>{
                var next=lib.Next();
                foreach(var shelf in next.Shelves)
                {
                    if(!checks.TryGetValue(shelf.Id,out var check))continue;
                    if(check.IsChecked==true){ if(!shelf.Entries.Contains(item.Id))shelf.Entries.Add(item.Id); }
                    else shelf.Entries.Remove(item.Id);
                }
                if(Data.Filled(name.Text))next.NewShelf(name.Text).Entries.Add(item.Id);
                SaveLibrary(next);
            },470);
            win.Fields.Children.Add(Gap(Field("新建选集并加入（可留空）",name),0,0,0,12));
            foreach(var shelf in lib.Shelves)
            {
                var check=new CheckBox{Content=shelf.Name+"  ·  "+shelf.Entries.Count+" 部",IsChecked=shelf.Entries.Contains(item.Id)};
                checks[shelf.Id]=check;
                win.Fields.Children.Add(Gap(check,3,6,0,8));
            }
            if(win.ShowDialog()==true)Notify("已更新私人选集");
        }

        FrameworkElement ShelfPanel(Window win,Action<string> open)
        {
            var root=new DockPanel();
            var picker=Name(new ComboBox{MaxDropDownHeight=260},"私人选集");
            var create=Small("新建选集",null);
            var rename=Small("改名",null);
            var remove=Small("删除选集",null);
            var membership=Name(Combo(new[]{"已选作品","从作品库挑选"}),"选集范围");
            var query=Name(Box(""),"搜索选集作品或创作者");
            query.ToolTip="筛选标题或创作者";
            query.MaxLength=160;
            var search=Ends(DirectoryInput(query,"筛选标题或创作者"),H(Gap(membership,8)));
            var actions=H(Gap(create,7),Gap(rename,7),Gap(remove,7));
            var caption=T("",12,Muted);
            var list=new OrganizerList();
            DockTop(root,Gap(Ends(picker,actions),0,0,0,8));
            DockTop(root,Gap(caption,0,0,0,8));
            DockTop(root,search);
            root.Children.Add(list);
            int serial=0;
            bool changing=false;
            string active=null;
            PersonalShelf Current()=>lib.Shelves.FirstOrDefault(x=>x.Id==active);

            void Modify(Action<PersonalShelf> apply)
            {
                try
                {
                    var next=lib.Next();
                    var shelf=next.Shelves.First(x=>x.Id==active);
                    apply(shelf);
                    SaveLibrary(next);
                    list.Redraw();
                }
                catch(Exception ex){Warn(win,ex);}
            }

            async void Draw()
            {
                if(changing)return;
                int current=++serial;
                var shelf=Current();
                bool exists=shelf!=null;
                rename.IsEnabled=remove.IsEnabled=picker.IsEnabled=exists;
                search.Visibility=exists ? Visibility.Visible:Visibility.Collapsed;
                caption.Text=exists ? "共 "+shelf.Entries.Count+" 部  ·  收录顺序可以调整。移出选集后，作品和手记仍在库中。" :
                    "为读过、看过、听过的作品建立自己的清单。选集仅随私人备份保存。";
                if(!exists)
                {
                    list.Show(Array.Empty<Work>(),"点“新建选集”开始挑选。也可以从单部作品的详情页加入。");
                    return;
                }
                var source=lib.Works;
                var owned=new HashSet<string>(shelf.Entries);
                bool picking=membership.SelectedIndex==1;
                string term=query.Text.Trim();
                try
                {
                    if(term.Length>0 || source.Count>1000)await System.Windows.Threading.Dispatcher.Yield();
                    if(term.Length>0){await Task.Delay(100);if(serial!=current || !root.IsLoaded)return;}
                    List<Work> Filter()
                    {
                        var match=term.Length>0?new SearchText(term):null;
                        IEnumerable<Work> all=source;
                        if(!picking)
                        {
                            var map=source.ToDictionary(w=>w.Id,StringComparer.OrdinalIgnoreCase);
                            all=shelf.Entries.Where(map.ContainsKey).Select(id=>map[id]);
                        }
                        return all.Where(w=>match==null || match.Matches(w.Title,w.Creator,w.External?.Item?.Original)).ToList();
                    }
                    var results=source.Count>1000 || term.Length>0 ? await Task.Run(Filter) : Filter();
                    if(serial!=current)return;
                    foreach(var w in list.Show(results,term.Length>0?"没有相符的作品。":picking?"先在作品库里记录一部作品。":"选集还是空的，切到“从作品库挑选”即可添加。"))
                    {
                        bool selected=owned.Contains(w.Id);
                        var toggle=Small(selected?"移出":"＋ 加入",()=>Modify(x=>{
                            if(selected)x.Entries.Remove(w.Id);
                            else if(!x.Entries.Contains(w.Id))x.Entries.Add(w.Id);
                        }));
                        var row=H();
                        if(!picking && term.Length==0)
                        {
                            int index=shelf.Entries.IndexOf(w.Id);
                            void Move(int delta)=>Modify(x=>{
                                int i=x.Entries.IndexOf(w.Id);
                                if(i<0 || i+delta<0 || i+delta>=x.Entries.Count)return;
                                x.Entries.RemoveAt(i);x.Entries.Insert(i+delta,w.Id);
                            });
                            var up=Small("上移",()=>Move(-1));
                            var down=Small("下移",()=>Move(1));
                            up.IsEnabled=index>0;down.IsEnabled=index+1<shelf.Entries.Count;
                            row.Children.Add(Gap(up,0,0,5));row.Children.Add(Gap(down,0,0,5));
                        }
                        row.Children.Add(toggle);
                        row.Children.Add(Gap(Small("查看  ›",()=>open(w.Id)),5));
                        list.AddRow(OrganizerList.Info(w.Title,EntryLine(w),picking && selected?"已在选集中":null,GreenText),row);
                    }
                }
                catch(Exception ex){if(serial==current && root.IsLoaded)Warn(win,ex);}
            }

            void SelectShelf()
            {
                if(changing)return;
                active=(picker.SelectedItem as PersonalShelf)?.Id;
                changing=true;
                query.Clear();
                membership.SelectedIndex=Current()?.Entries.Count==0?1:0;
                changing=false;
                list.First();
            }
            void Load(string id)
            {
                changing=true;
                picker.ItemsSource=lib.Shelves;
                picker.SelectedItem=lib.Shelves.FirstOrDefault(x=>x.Id==id)??lib.Shelves.FirstOrDefault();
                changing=false;
                SelectShelf();
            }
            void EditName(bool isNew)
            {
                var name=Name(Box(isNew?"":Current()?.Name),"选集名称");
                name.MaxLength=40;
                var editor=new Editor(win,isNew?"新建私人选集":"选集改名","最多40个字，选集不会出现在对外分享里。",()=>{
                    var next=lib.Next();
                    string id=active,title=name.Text.Trim();
                    if(isNew)id=next.NewShelf(title).Id;
                    else
                    {
                        Data.Check(Library.ShelfTitle(title),"请填写选集名称。");
                        Data.Check(!next.Shelves.Any(x=>x.Id!=id && string.Equals(x.Name,title,StringComparison.OrdinalIgnoreCase)),"已有同名选集。");
                        next.Shelves.First(x=>x.Id==id).Name=title;
                    }
                    SaveLibrary(next);
                    active=id;
                },350);
                editor.Fields.Children.Add(Field("选集名",name));
                editor.Loaded+=(s,e)=>{name.Focus();name.SelectAll();};
                if(editor.ShowDialog()==true) Load(active);
            }
            create.Click+=(s,e)=>EditName(true);
            rename.Click+=(s,e)=>EditName(false);
            remove.Click+=(s,e)=>{
                if(Current()==null || !Confirm(win,"删除选集“"+Current().Name+"”？作品、评分和手记会留在作品库。"))return;
                try
                {
                    var next=lib.Next();
                    next.Shelves.RemoveAll(x=>x.Id==active);
                    SaveLibrary(next);Load(null);
                }
                catch(Exception ex){Warn(win,ex);}
            };
            query.TextChanged+=(s,e)=>{if(!changing)list.First();};
            membership.SelectionChanged+=(s,e)=>{if(!changing)list.First();};
            picker.DisplayMemberPath="Name";
            picker.SelectionChanged+=(s,e)=>SelectShelf();
            list.Redraw=Draw;
            root.Unloaded+=(s,e)=>++serial;
            Load(null);
            return root;
        }
    }
}
