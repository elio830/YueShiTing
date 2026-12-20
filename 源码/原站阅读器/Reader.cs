using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace SourceReader
{
    public static class Reader
    {
        public static void Open(Window owner, string url, string site, Action<string, string, string> selected)
        {
            var start = new Uri(url);
            string domain = site == "豆瓣" ? "douban.com" : site=="Goodreads" ? "goodreads.com" : "rateyourmusic.com";
            bool Allowed(string s)
            {
                Uri u;
                return Uri.TryCreate(s, UriKind.Absolute, out u) && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo == "" && (u.Host == domain || u.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));
            }

            if (!Allowed(url))
                throw new ArgumentException("平台网址尚未通过核对。");
            bool SamePage(string s)
            {
                if (!Allowed(s))
                    return false;
                var u = new Uri(s);
                return u.Host == start.Host && (u.AbsolutePath.TrimEnd('/') == start.AbsolutePath.TrimEnd('/') || u.AbsolutePath.TrimEnd('/') == start.AbsolutePath.TrimEnd('/') + "/reviews" || u.AbsolutePath.TrimEnd('/') == start.AbsolutePath.TrimEnd('/') + "/comments");
            }

            var w = new Window
            {
                Owner = owner,
                Title = site + " · 评分与评论原站",
                Width = Math.Min(1020, SystemParameters.WorkArea.Width),
                Height = Math.Min(800, SystemParameters.WorkArea.Height),
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            var dock = new DockPanel
            {
                Margin = new Thickness(12)
            };
            w.Content = dock;
            var note = new TextBlock
            {
                Text = "选中有权留存的评分或摘录，右键保存。摘录限 2 到 240 个字符，请勿擅自转载。",
                Margin = new Thickness(3, 4, 3, 7),
                TextWrapping = TextWrapping.Wrap
            };
            Button back = new Button
            {
                Content = "返回该作品"
            }, external = new Button
            {
                Content = "用默认浏览器打开"
            }, close = new Button
            {
                Content = "关闭"
            };
            var nav = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            nav.Children.Add(back);
            nav.Children.Add(external);
            nav.Children.Add(close);
            var origin = new TextBlock
            {
                Text = url,
                Margin = new Thickness(5),
                TextWrapping = TextWrapping.Wrap
            };
            var box = new StackPanel();
            box.Children.Add(nav);
            box.Children.Add(origin);
            box.Children.Add(note);
            DockPanel.SetDock(box, Dock.Top);
            dock.Children.Add(box);
            var web = new WebView2();
            dock.Children.Add(web);
            bool closed = false;
            back.Click += (o, e) =>
            {
                if (web.CoreWebView2 != null)
                    web.CoreWebView2.Navigate(url);
            };
            close.Click += (o, e) => w.Close();
            external.Click += (o, e) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch (Exception ex)
                {
                    note.Text = ex.Message;
                }
            };
            w.Closed += (o, e) =>
            {
                closed = true;
                web.Dispose();
            };
            w.Loaded += async (o, e) =>
            {
                try
                {
                    string path = Path.GetDirectoryName(typeof(Reader).Assembly.Location);
                    string arch = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
                    CoreWebView2Environment.SetLoaderDllFolderPath(Path.Combine(path, "runtimes", "win-" + arch, "native"));
                    var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "阅视听", "公开预览原站"), null);
                    if (closed)
                        return;
                    await web.EnsureCoreWebView2Async(env);
                    if (closed)
                        return;
                    var c = web.CoreWebView2;
                    c.Settings.AreHostObjectsAllowed = false;
                    c.Settings.IsWebMessageEnabled = false;
                    c.Settings.IsPasswordAutosaveEnabled = false;
                    c.Settings.IsGeneralAutofillEnabled = false;
                    c.PermissionRequested += (a, b) => b.State = CoreWebView2PermissionState.Deny;
                    c.DownloadStarting += (a, b) => b.Cancel = true;
                    c.NavigationStarting += (a, b) =>
                    {
                        if (!Allowed(b.Uri))
                        {
                            b.Cancel = true;
                            note.Text = "已停在平台原站。如需前往其他网站，请使用默认浏览器。";
                        }
                    };
                    c.NewWindowRequested += (a, b) =>
                    {
                        b.Handled = true;
                        if (Allowed(b.Uri))
                            c.Navigate(b.Uri);
                    };
                    c.SourceChanged += (a,b) => origin.Text = c.Source;
                    c.ContextMenuRequested += (a, b) =>
                    {
                        if (!b.ContextMenuTarget.IsRequestedForMainFrame || !SamePage(c.Source) || !SamePage(b.ContextMenuTarget.PageUri) || !b.ContextMenuTarget.HasSelection || b.ContextMenuTarget.IsEditable)
                            return;
                        var text = (b.ContextMenuTarget.SelectionText ?? "").Trim();
                        if (text.Trim().Length == 0 || text.Trim().Length > 240)
                            return;
                        string from = c.Source;
                        foreach (var pair in new[]
                        {
                            new[]
                            {
                                "评分",
                                "留存这一平台评分"
                            },
                            new[]
                            {
                                "短评",
                                "留存为短评摘录"
                            },
                            new[]
                            {
                                "长评",
                                "留存为长评摘录"
                            }
                        }

                        )
                        {
                            var item = env.CreateContextMenuItem(pair[1], null, CoreWebView2ContextMenuItemKind.Command);
                            item.CustomItemSelected += (sender, args) => w.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (closed)
                                    return;
                                try
                                {
                                    selected(pair[0], text, from);
                                    note.Text = "已加入当前作品资料卡。新作品请在写手记时保存。";
                                }
                                catch (Exception ex)
                                {
                                    note.Text = ex.Message;
                                }
                            }));
                            b.MenuItems.Insert(0, item);
                        }
                    };
                    c.Navigate(url);
                }
                catch (Exception ex)
                {
                    if (!closed)
                        note.Text = "内置阅读器不可用，可用默认浏览器打开。" + ex.GetBaseException().Message;
                }
            };
            w.ShowDialog();
        }
    }
}