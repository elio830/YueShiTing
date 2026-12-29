using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;

namespace Journal
{
    partial class Desk
    {
        HomePosters homePosters = new HomePosters();
        int posterGeneration;
        readonly SemaphoreSlim homeWorker = new SemaphoreSlim(1, 1);
        LibraryView homeView;
        CancellationTokenSource homeSearch;
        bool HomeSearching => homeSearch != null;

        void CancelHomeSearch()
        {
            var previous = homeSearch;
            homeSearch = null;
            previous?.Cancel();
        }

        void RefreshRows(string restoreId = null)
        {
            CancelHomeSearch();
            if (posterGeneration != libraryGeneration)
            {
                posterGeneration = libraryGeneration;
                homePosters = new HomePosters();
                homeUpdates.Clear();
            }
            if (!ReferenceEquals(homeView?.Source, lib)) homeView = new LibraryView(lib);
            // The initial list and Escape need no index of the journal text.
            if (lib.Works.Count == 0 || !Data.Filled(term) &&
                (order == 0 || homeView.Ready(order) || lib.Works.Count < 1000))
            {
                ShowRows(homeView.Find(kind, term, order, typeFilter),restoreId);
                return;
            }

            var request = homeSearch = CancellationTokenSource.CreateLinkedTokenSource(coverStop.Token);
            var owner = page.Content;
            var view = homeView;
            var category = kind;
            var words = term;
            var sort = order;
            var form = typeFilter;
            blank.Visibility = Visibility.Collapsed;
            ShowLibraryStatus(Data.Filled(words) ? "搜索中…" : "排序中…");

            // Coalesce changes already queued by input/IME, then move CPU work off
            // the dispatcher. Never let a late query replace another page or snapshot.
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(async () =>
            {
                bool Current() => request == homeSearch && !request.IsCancellationRequested && owner == page.Content;
                try
                {
                    if (!Current()) return;
                    var token = request.Token;
                    await homeWorker.WaitAsync(token);
                    Work[] result;
                    try
                    {
                        result = await Task.Run(() => view.Find(category, words, sort, form, token), token);
                    }
                    finally { homeWorker.Release(); }
                    if (!Current()) return;
                    if (!ReferenceEquals(view.Source, lib)) { RefreshRows(restoreId); return; }
                    ShowRows(result,restoreId);
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (Exception)
                {
                    if (Current())
                    {
                        ShowLibraryStatus("筛选失败");
                        Notify("请调整关键词或清空搜索重试，已有手记未修改。");
                    }
                }
                finally
                {
                    if (request == homeSearch) homeSearch = null;
                    request.Dispose();
                }
            }));
        }

        // Background metadata repairs may replace a Work while this result is displayed.
        // Do not enumerate the virtual list or decode an off-screen poster to update it.
        readonly Dictionary<string, Work> homeUpdates = new Dictionary<string, Work>();
        void UpdateHomeCover(Work updated)
        {
            if (shownRows == null || shownRows.Count == 0) return;
            var row = shownRows.Realized(item => item.Id == updated.Id);
            if (row != null) row.UpdateCover(updated.External?.Thumbnail);
            else homeUpdates[updated.Id] = updated;
        }

        Func<Work, Task<byte[]>> homeLoader;
        Row HomeRow(Work source,int index)
        {
            var work = homeUpdates.TryGetValue(source.Id, out var updated) ? updated : source;
            return new Row(work, online,
                online && work.External?.Item != null ? homeLoader ?? (homeLoader = LibraryCover) : null,
                homePosters, coverStop.Token, index);
        }

        // A detail opened from the library can reuse its live, virtualized list. Anything
        // that changes the journal, filter or theme invalidates this shortcut.
        Func<bool> CaptureHome(string workId)
        {
            if (openId!=null || HomeSearching || list==null || !list.IsLoaded ||
                !(page.Content is DockPanel home) || !list.IsDescendantOf(home)) return null;
            var before = (kind,term,order,typeFilter,gallery,UI.Night,libraryGeneration);
            var original = list;
            var first = FirstCard(original);
            var start = first?.DataContext as Row ?? (first?.DataContext as List<Row>)?.FirstOrDefault();
            string anchor = start?.Id ?? workId;
            var viewer = HomeScroll(first);
            double offset = viewer?.VerticalOffset ?? 0;
            var focus = original.IsKeyboardFocusWithin ? Keyboard.FocusedElement as FrameworkElement : null;
            return () =>
            {
                if (original!=list || !before.Equals((kind,term,order,typeFilter,gallery,UI.Night,libraryGeneration)))
                    return false;
                // An edit or background repair invalidates all rows. Rebuild from the latest
                // snapshot, then locate the old top work by ID, even after asynchronous filtering.
                if (!ReferenceEquals(homeView?.Source,lib))
                {
                    BuildHome(anchor);
                    return true;
                }
                details?.Stop();
                details = null;
                openId = null;
                Sidebar();
                page.Content = home;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                    if (page.Content!=home || list!=original) return;
                    if (focus?.IsVisible==true && focus.IsDescendantOf(original)) focus.Focus();
                    if (viewer?.IsLoaded==true) viewer.ScrollToVerticalOffset(offset);
                }));
                return true;
            };
        }

        int homeAnchor;
        static ListBoxItem FirstCard(ListBox target)
        {
            if (target.InputHitTest(new Point(22, 4)) is DependencyObject hit &&
                target.ContainerFromElement(hit) is ListBoxItem item) return item;
            return target.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem;
        }

        static ScrollViewer HomeScroll(ListBoxItem row)
        {
            DependencyObject node = row;
            while (node != null && !(node is ScrollViewer)) node = System.Windows.Media.VisualTreeHelper.GetParent(node);
            return node as ScrollViewer;
        }

        void PlaceCard(System.Collections.IList display, int index, bool uniform)
        {
            if (index <= 0 || index >= display.Count) return;
            var owner = list;
            bool Current() => owner == list && display == owner.ItemsSource && owner.IsLoaded;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                if (!Current()) return;
                if (uniform && FirstCard(owner) is ListBoxItem first && first.ActualHeight > 0 &&
                    HomeScroll(first) is ScrollViewer shelf)
                {
                    shelf.ScrollToVerticalOffset(index * first.ActualHeight);
                    return;
                }
                owner.ScrollIntoView(display[index]);
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (!Current() || !(owner.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem row) ||
                        !(HomeScroll(row) is ScrollViewer viewer)) return;
                    viewer.ScrollToVerticalOffset(viewer.VerticalOffset + row.TranslatePoint(new Point(), owner).Y);
                }));
            }));
        }

        // A fixed set of presenters lets the recycling ListBox reuse each card. A nested
        // ItemsControl discarded all of its containers whenever one line scrolled off-screen.
        static DataTemplate ShelfTemplate(int columns)
        {
            var grid = new FrameworkElementFactory(typeof(System.Windows.Controls.Primitives.UniformGrid));
            grid.SetValue(System.Windows.Controls.Primitives.UniformGrid.RowsProperty,1);
            grid.SetValue(System.Windows.Controls.Primitives.UniformGrid.ColumnsProperty,columns);
            var card = (DataTemplate)Application.Current.FindResource("ShelfCard");
            for (int i=0; i<columns; i++)
            {
                var cell = new FrameworkElementFactory(typeof(ContentPresenter));
                cell.SetValue(ContentPresenter.ContentTemplateProperty,card);
                cell.SetBinding(ContentPresenter.ContentProperty,new System.Windows.Data.Binding("["+i+"]"));
                grid.AppendChild(cell);
            }
            return new DataTemplate { VisualTree = grid };
        }

        void BindShelf(int columns, int first = 0)
        {
            homeAnchor = first;
            var rows = shownRows;
            if (list.ItemTemplate==null || !Equals(list.Tag,columns))
            {
                list.ItemsSource = null;
                list.ItemTemplate = ShelfTemplate(columns);
                list.Tag = columns;
            }
            var lines = new HomeItems<List<Row>>((rows.Count + columns - 1) / columns, line =>
            {
                int start = line * columns;
                int count = Math.Min(columns, rows.Count - start);
                var cards = new List<Row>(columns);
                for (int i = 0; i < count; i++) cards.Add(rows[start + i]);
                for (int i=count; i<columns; i++) cards.Add(null);
                return cards;
            });
            list.ItemsSource = lines;
            PlaceCard(lines, first / columns, true);
        }
    }
}
