using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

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

        void RefreshRows()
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
                ShowRows(homeView.Find(kind, term, order, typeFilter));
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
            resultText.Text = Data.Filled(words) ? "正在搜索…" : "正在排序…";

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
                    if (!ReferenceEquals(view.Source, lib)) { RefreshRows(); return; }
                    ShowRows(result);
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (Exception)
                {
                    if (Current())
                    {
                        resultText.Text = "未能完成筛选";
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
        Row HomeRow(Work source)
        {
            var work = homeUpdates.TryGetValue(source.Id, out var updated) ? updated : source;
            return new Row(work, online,
                online && work.External?.Item != null ? homeLoader ?? (homeLoader = LibraryCover) : null,
                homePosters, coverStop.Token);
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

        void BindShelf(int columns, int first = 0)
        {
            homeAnchor = first;
            var rows = shownRows;
            list.Tag = columns;
            var lines = new HomeItems<List<Row>>((rows.Count + columns - 1) / columns, line =>
            {
                int start = line * columns;
                int count = Math.Min(columns, rows.Count - start);
                var cards = new List<Row>(count);
                for (int i = 0; i < count; i++) cards.Add(rows[start + i]);
                return cards;
            });
            list.ItemsSource = lines;
            PlaceCard(lines, first / columns, true);
        }
    }
}
