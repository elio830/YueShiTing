using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;

namespace Journal
{
    partial class Desk
    {
        internal static Grid TasteCreditField(TextBox input) => DirectoryInput(input, "按中外文姓名或库内作品名筛选");

        void OpenCreatorProfile(CreatorHit person, List<Pick> loaded, Action back, ResultPosition position) =>
            OpenTaste(new TasteView { Position = position }, person, loaded, back);

        // The directory restores the same controls after saving from a row.
        // Invalidate its badge on a save, without reloading the public directory.
        void BindCreatorCount(Button button, CreatorHit person, int initial, long revision, CancellationToken token)
        {
            void Display(int value) => button.Content = value == 0 ? (object)"创作者档案" :
                H(T("创作者档案", 12), Gap(T("已体验" + value + "部", 12, GreenText, true), 8));
            async void Update(object sender, RoutedEventArgs e)
            {
                if (token.IsCancellationRequested || !button.IsLoaded || revision == saveRevision) return;
                long stamp = saveRevision;
                var works = lib.Works.ToArray();
                Display(0);
                try
                {
                    int n = await Task.Run(() => TasteData.Linked(works, person, token, out _).Count, token);
                    if (token.IsCancellationRequested || !button.IsLoaded || stamp != saveRevision) return;
                    revision = stamp;
                    Display(n);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                catch (Exception ex) { System.Diagnostics.Trace.TraceWarning("刷新创作者记录数 " + ex.GetType().Name); }
            }
            Display(initial);
            button.Loaded += Update;
            Update(null, null);
        }

        void OpenTaste(TasteView view, CreatorHit person, List<Pick> loaded, Action back)
        {
            if (EditingRecord) { Notify("请先保存或取消当前记录。"); return; }
            int generation = libraryGeneration;
            void Return()
            {
                if (generation != libraryGeneration) { ShowHome(); return; }
                CreatorPage(person, back, view);
            }
            try
            {
                var pane = new TasteWindow(this, view, lib.Works.ToArray(), lib.Wishes.ToArray(), person, loaded.ToArray());
                pane.Show();
                if (!IsLoaded || generation != libraryGeneration) return;
                if (pane.Record != null)
                {
                    OpenEntryDetail(pane.Record,generation,"‹  返回创作者档案",Return);
                }
                else if (pane.Candidate != null)
                {
                    var pick = Catalog.CopyTastePick(pane.Candidate);
                    DiscoverFrame(pick.Display, pick.By, 0);
                    Preview(pick, Return, localOnly: person.LocalOnly);
                }
            }
            catch (Exception ex) { Warn(this, ex); }
        }
    }
}
