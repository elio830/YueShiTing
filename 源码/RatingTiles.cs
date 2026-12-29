using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using static Journal.UI;

namespace Journal
{
    // Fit the detail column at different window sizes, keeping dates and scores together.
    sealed class RatingTiles : WrapPanel
    {
        protected override Size MeasureOverride(Size constraint)
        {
            if (constraint.Width>90 && !double.IsInfinity(constraint.Width) && Children.Count!=0)
            {
                int columns = Math.Min(Children.Count, Math.Max(1,(int)(constraint.Width/130)));
                if (columns==3 && Children.Count==4) columns=2;
                double cell=Math.Floor(constraint.Width/columns);
                foreach (Button b in Children)
                {
                    bool strip=b==Children[Children.Count-1] && (bool)b.Tag && Children.Count>1 &&
                        Children.Count%columns==1 && constraint.Width>=255 && !(bool)((Button)Children[Children.Count-2]).Tag;
                    double w=(strip?constraint.Width:cell)-b.Margin.Left-b.Margin.Right;
                    if (b.Width!=w) b.Width=Math.Max(1,w);
                    if (!(bool)b.Tag) continue;
                    // With one unavailable source at the end, use a compact, full-width action.
                    var info=(StackPanel)b.Content;
                    info.Orientation=strip ? Orientation.Horizontal : Orientation.Vertical;
                    if (strip)
                    {
                        info.Children[1].Visibility=Visibility.Collapsed;
                        ((FrameworkElement)info.Children[2]).Margin=new Thickness(12,0,12,0);
                        b.MinHeight=41;
                    }
                    else
                    {
                        info.Children[1].Visibility=Visibility.Visible;
                        ((FrameworkElement)info.Children[2]).Margin=new Thickness();
                        b.MinHeight=76;
                    }
                }
            }
            return base.MeasureOverride(constraint);
        }

        internal void PlaceAvailableFirst()
        {
            var ordered=Children.OfType<Button>().OrderBy(b=>b.Tag is bool missing && missing).ToArray();
            Children.Clear();
            foreach (var b in ordered)
            {
                b.Width=double.NaN;
                b.Padding=new Thickness(10,8,9,8);
                Children.Add(b);
            }
        }
    }

    partial class Lens
    {
        internal IEnumerable<Rating> SavedRatings;
        internal MatchItem SavedItem;
        internal bool EntryDraft;

        internal Rating SavedRating(string site, MatchItem item)
        {
            bool local = SavedRatings!=null && Catalog.SameSnapshotIdentity(SavedItem,item);
            bool Match(Rating r)
            {
                var name=Catalog.SavedSiteName(r?.Site);
                if (!Data.Filled(name) || !string.Equals(name,site,StringComparison.OrdinalIgnoreCase)) return false;
                return Catalog.RatingBelongsTo(item,r,site,Current?.Item==item ? Catalog.SourcePage(Current,site) : null);
            }
            if(local)
            {
                var matches=SavedRatings.Where(Match).OrderByDescending(r=>r.Date,StringComparer.Ordinal).ToList();
                var manual=matches.FirstOrDefault();
                if(manual!=null)return matches.Any(r=>r.Date==manual.Date && r.Value!=manual.Value) ? null : manual;
            }
            return (owner as Desk ?? owner?.Owner as Desk)?.PriorSourceScore(site,item);
        }

        static string MissingLabel(string site,string state,string missing)
        {
            if(PublicOptions.Offline)return "离线 · 无快照";
            if(missing=="自动查询已关" || missing=="来源已关闭")return missing;
            string source=site=="Rate Your Music"?"RYM 原站":site;
            // Imported personal snapshots can include old site failures. These
            // pages are manual-only in the public build.
            if((site=="豆瓣" || site=="Rate Your Music") && state.Contains(source+" 访问受限"))return missing;
            if(state.Contains(source+" 等待超时"))return "查询超时";
            if(state.Contains(source+" 条目未找到"))return "未找到原页";
            if(state.Contains(source+" 来源繁忙"))return "来源繁忙";
            if(state.Contains(source+" 资料未通过核对") || state.Contains(source+" 未核实，"))return "待核对版本";
            if(state.Contains(source+" 暂无公开评分"))return "暂无公开评分";
            var host=site=="豆瓣"?"douban.com":site=="Rate Your Music"?"rateyourmusic.com":null;
            if(host!=null && state.Contains(source+" 访问受限") && SourceTraffic.Notice(host)==null)
                return "上次查询受限";
            if (state.Contains(source+" 访问受限（请求过快）")) return "稍后再查";
            if (state.Contains(source+" 访问受限（需原站验证）")) return "原站需验证";
            if (state.Contains(source+" 访问受限（来源繁忙）")) return "来源繁忙";
            if (state.Contains(source+" 访问受限（原站拒绝访问）")) return "需前往原站";
            if (state.Contains(source+" 访问受限")) return "访问受限";
            if (state.Contains(source+" 暂不可用")) return "读取失败";
            return missing;
        }

        // Save from a user-confirmed page only. A title search can never supply a score.
        FrameworkElement RecordScore(Snapshot source, string site, string page)
        {
            var row=Columns("*","Auto");
            var field=UI.Name(Box(),site+"原站评分");
            field.MaxLength=12;
            field.MinWidth=60;
            var note=T("请核对原站作品，填入"+(site=="豆瓣"?"10":"5")+"分制的总分。",11,Muted);
            void Save()
            {
                try
                {
                    Data.Check(!Working && Current==source && Catalog.SameSnapshotIdentity(source.Item,Picked),
                        "已切换作品，请重新核对。");
                    var next=Data.Copy(Current);
                    Catalog.AddSelection(next,site,page,"评分",field.Text.Normalize(System.Text.NormalizationForm.FormKC).Trim());
                    saved?.Invoke(next);
                    Current=previous=next;
                    Draw(next);
                    status.Text=EntryDraft ? site+"评分已填入，保存手记后生效。" : site+"评分已选存 · "+Data.Today;
                }
                catch(Exception ex){note.Text=ex.Message;note.Foreground=B(Rust);}
            }
            field.KeyDown+=(o,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Save();}};
            At(row,field,0);
            At(row,Gap(Small(EntryDraft?"填入评分":"保存评分",Save),6),1);
            return Gap(new Expander{Header="补记"+(site=="Rate Your Music"?"RYM":site)+"原站评分",
                Content=V(Gap(note,0,4,0,6),row)},0,1,0,4);
        }

        void AddMissingRatingAction(Snapshot s, string site)
        {
            if (Working || s.Pending || saved==null && !EntryDraft)return;
            var stored=s.Scores.FirstOrDefault(x=>x.Site==site && Catalog.RatingBelongsTo(s.Item,x,site));
            if ((stored??SavedRating(site,s.Item))?.Date==Data.Today) return;
            var page=Catalog.SourcePage(s,site);
            if (page!=null) body.Children.Add(RecordScore(s,site,page));
        }

        // Collect reports cumulative snapshots. Draw only the newest update waiting for
        // the UI thread. Never replace the final result or a later work's preview.
        Action<Snapshot> RatingProgress(MatchItem m, byte[] thumbnail, CancellationToken token,bool reference)
        {
            var dispatcher=Dispatcher;
            var request=active;
            Snapshot latest=null;
            return part=>{
                if (token.IsCancellationRequested || Interlocked.Exchange(ref latest,part)!=null) return;
                dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
                    var p=Interlocked.Exchange(ref latest,null);
                    if (token.IsCancellationRequested || request!=active || !Working || p==null || !Accepts(p.Item)) return;
                    p.Pending=true;
                    p.ReferenceEdition=reference;
                    if(p.Thumbnail==null && p.Item.Key==m.Key)p.Thumbnail=thumbnail;
                    Current=Catalog.KeepPrevious(p,previous);
                    Draw(Current);
                    if (Current.Scores.Count!=0)
                        status.Text="已显示 "+Current.Scores.Count+" 项评分，正在补查其他来源…";
                }));
            };
        }
    }
}

