using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using static Journal.UI;
using Microsoft.Win32;

namespace Journal
{
    [DataContract]
    internal sealed class SharePayload
    {
        [DataMember(IsRequired = true)]
        public int Version = 1;
        [DataMember(IsRequired = true)]
        public string Type;
        [DataMember(IsRequired = true)]
        public string Created;
        [DataMember(IsRequired = true)]
        public List<Work> Works = new List<Work>();
    }

    internal sealed class ShareMerge
    {
        public int Added;
        public int Skipped;
        public int Conflicts;
        public Work Opened;
    }

    static class SharePackage
    {
        internal const string Scheme = "yst";
        internal const string FileExtension = ".ystshare";
        const string Prefix = "yst://share/";
        const int Version = 1;
        const int MaxPackedBytes = 32 * 1024 * 1024;
        const int MaxLinkTextBytes = 64 * 1024 * 1024;
        const int MaxFileTextBytes = 128 * 1024 * 1024;

        static DataContractJsonSerializer Codec()
        {
            return new DataContractJsonSerializer(typeof(SharePayload), new DataContractJsonSerializerSettings
            {
                MaxItemsInObjectGraph = int.MaxValue
            });
        }

        internal static Work Selection(Work w, Snapshot ext, bool words, bool platforms, bool excerpts, bool includeCover, bool ownScore = true, bool times = true)
        {
            if (WorkTypes.IsMusical(w)) ext = null;
            var shared = new Work
            {
                Id = w.Id, ShareOriginId = w.ShareOriginId, Kind = w.Kind, Title = w.Title, Creator = w.Creator, Form = w.Form,
                Date = times ? w.Date : "", Score = ownScore ? w.Score : null, Impression = words ? w.Impression : null,
                RecordedAt = times ? w.RecordedAt : null, RecordedOn = times ? w.RecordedOn : null,
                Notes = words ? w.Notes : null, Discovered = w.Discovered == null || WorkTypes.IsMusical(w) ? null : Data.Copy(w.Discovered),
                ChartOrigin = platforms ? w.ChartOrigin : null,
                Ratings = platforms ? w.Ratings.ToList() : new List<Rating>(),
                Clips = excerpts ? w.Clips.ToList() : new List<Clip>()
            };
            if(words && w.Experiences!=null) shared.Experiences=w.Experiences.Select(e=>new Experience{Date=times?e.Date:"",RecordedAt=times?e.RecordedAt:null,RecordedOn=times?e.RecordedOn:null,Score=ownScore?e.Score:null,Impression=e.Impression,Notes=e.Notes}).ToList();
            if (ext?.Item != null)
                shared.External = new Snapshot
                {
                    Item = Data.Copy(ext.Item), Date = ext.Date, SourcesVersion = ext.SourcesVersion, ReferenceEdition = ext.ReferenceEdition,
                    Scores = platforms ? ext.Scores.ToList() : new List<Rating>(),
                    References = platforms ? ext.References : null,
                    Reviews = excerpts ? ext.Reviews.ToList() : new List<Clip>(),
                    Thumbnail = includeCover ? ext.Thumbnail : null
                };
            if(!includeCover)
                foreach(var item in new[]{shared.External?.Item,shared.Discovered?.Item}.Where(i=>i!=null))item.Pic=null;
            if (!platforms && shared.Discovered != null) shared.Discovered.Initial = null;
            if (!platforms)
                foreach (var item in new[] { shared.External?.Item, shared.Discovered?.Item }.Where(i => i != null))
                {
                    item.Community = null;
                    item.CommunityVotes = null;
                }
            return shared;
        }

        internal static string WorkLink(Work w, Snapshot ext, bool words, bool platforms, bool excerpts)
        {
            return Link(new SharePayload
            {
                Type = "work", Created = Data.Today,
                Works = new List<Work> { Selection(w, ext, words, platforms, excerpts, false) }
            });
        }

        internal static byte[] WorkBytes(Work w)
        {
            return Bytes(new SharePayload
            {
                Type = "work",
                Created = Data.Today,
                Works = new List<Work> { Data.Copy(w) }
            });
        }

        internal static byte[] LibraryBytes(Library library)
        {
            return Bytes(new SharePayload
            {
                Type = "library",
                Created = Data.Today,
                Works = library.Works.ToList()
            });
        }

        internal static List<Work> CollectionSelection(Library library, ICollection<string> kinds,
            bool ownScore, bool words, bool platforms, bool excerpts, bool covers, bool times=true) => library.Works
            .Where(w => kinds.Contains(w.Kind)).Select(w => Selection(w, w.External, words, platforms, excerpts, covers, ownScore,times)).ToList();

        static string Link(SharePayload payload)
        {
            byte[] packed = Pack(payload, MaxLinkTextBytes);
            Data.Check(packed.Length <= MaxPackedBytes, "这次分享超出链接容量，请减少勾选内容或分开分享。");
            return Prefix + ToUrlBase64(packed);
        }

        static byte[] Bytes(SharePayload payload)
        {
            var packed = Pack(payload, MaxFileTextBytes);
            Data.Check(packed.Length <= MaxPackedBytes, "分享包超过 32 MiB，请减少内容，或改用「备份与恢复」的完整备份。");
            return packed;
        }

        static byte[] Pack(SharePayload payload, int maxTextBytes)
        {
            Data.Check(payload != null && payload.Version == Version && (payload.Type == "work" || payload.Type == "library"), "分享内容类型无效。");
            Data.Check(payload.Works != null && payload.Works.Count > 0, "没有可分享的作品。");
            foreach (var w in payload.Works)
                Data.Validate(w);
            if(payload.Works.Any(w=>w.Cinema || w.Experiences?.Any(e=>e.Cinema)==true || Experience.AllMedia(w).Any()))
            {
                // Keep cinema visits and private media out of ordinary sharing, including low-level exports.
                payload=new SharePayload{Type=payload.Type,Created=payload.Created,
                    Works=payload.Works.Select(w=>Selection(w,w.External,true,true,true,true)).ToList()};
            }
            using (var json = new MemoryStream())
            {
                Codec().WriteObject(json, payload);
                Data.Check(json.Length <= maxTextBytes, maxTextBytes == MaxLinkTextBytes ? "所选文字超出链接容量。" : "分享包内容过大，请减少内容，或改用完整备份。");
                using (var output = new MemoryStream())
                {
                    using (var zip = new GZipStream(output, CompressionLevel.Optimal, true))
                    {
                        json.Position = 0;
                        json.CopyTo(zip);
                    }
                    return output.ToArray();
                }
            }
        }

        static void ExcludePrivateFields(Work w)
        {
            w.Cinema = w.ReRelease = false;
            w.Attachments = null;
            if (w.Experiences == null) return;
            foreach (var e in w.Experiences)
            {
                e.Cinema = e.ReRelease = false;
                e.Attachments = null;
            }
        }

        static SharePayload Unpack(byte[] packed, int maxTextBytes)
        {
            Data.Check(packed != null && packed.Length > 0 && packed.Length <= MaxPackedBytes, "分享包为空或过大。");
            using (var input = new MemoryStream(packed))
            using (var zip = new GZipStream(input, CompressionMode.Decompress))
            using (var json = new MemoryStream())
            {
                var buffer = new byte[81920];
                int count;
                while ((count = zip.Read(buffer, 0, buffer.Length)) > 0)
                {
                    Data.Check(json.Length + count <= maxTextBytes, "分享内容超过可打开的容量。");
                    json.Write(buffer, 0, count);
                }
                json.Position = 0;
                var payload = (SharePayload)Codec().ReadObject(json);
                Data.Check(payload != null && payload.Version == Version, "分享包版本不受支持。");
                Data.Check((payload.Type == "work" || payload.Type == "library") && payload.Works != null && payload.Works.Count > 0, "分享包没有有效作品。");
                Data.Check(payload.Type != "work" || payload.Works.Count == 1, "单篇分享包包含多条作品。");
                foreach (var w in payload.Works)
                {
                    Data.Validate(w);
                    ExcludePrivateFields(w);
                }
                return payload;
            }
        }

        internal static SharePayload ReadFile(string path)
        {
            Data.Check(File.Exists(path), "找不到这个阅视听分享包。");
            Data.Check(new FileInfo(path).Length <= MaxPackedBytes, "分享包超过 32 MiB，无法打开。");
            return Unpack(File.ReadAllBytes(path), MaxFileTextBytes);
        }

        internal static SharePayload ReadArgument(string argument)
        {
            Data.Check(Data.Filled(argument), "分享链接为空。");
            if (!IsLink(argument))
            {
                Data.Check(argument.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase), "请打开阅视听分享链接或 .ystshare 分享包。");
                return ReadFile(argument);
            }
            var encoded = argument.Substring(Prefix.Length).Trim();
            Data.Check(encoded.Length > 0 && encoded.Length <= ((MaxPackedBytes + 2) / 3) * 4, "阅视听分享链接不完整或过长。");
            return Unpack(FromUrlBase64(encoded), MaxLinkTextBytes);
        }

        internal static bool IsLink(string text) => text != null && text.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

        internal static bool IsArgument(string argument)
        {
            return Data.Filled(argument) && (IsLink(argument) || argument.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase) && File.Exists(argument));
        }

        static string ToUrlBase64(byte[] bytes)
        {
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        static byte[] FromUrlBase64(string value)
        {
            try
            {
                value = value.Replace('-', '+').Replace('_', '/');
                switch (value.Length % 4)
                {
                    case 2: value += "=="; break;
                    case 3: value += "="; break;
                    case 1: throw new FormatException();
                }
                return Convert.FromBase64String(value);
            }
            catch (Exception e)
            {
                throw new InvalidDataException("阅视听分享链接已损坏或被截断。", e);
            }
        }

        internal static ShareMerge Merge(Library target, SharePayload payload)
        {
            var result = new ShareMerge();
            var origins = new HashSet<string>(payload.Works.Select(w => w.ShareOriginId ?? w.Id), StringComparer.OrdinalIgnoreCase);
            var fingerprints = target.Works.Where(w => origins.Contains(w.ShareOriginId ?? w.Id))
                .GroupBy(Fingerprint).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var ids = new HashSet<string>(target.Works.Select(w => w.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var incoming in payload.Works)
            {
                var fingerprint = Fingerprint(incoming);
                if (fingerprints.TryGetValue(fingerprint, out var same))
                {
                    result.Skipped++;
                    result.Opened = result.Opened ?? same;
                    continue;
                }

                var copy = Data.Copy(incoming);
                ExcludePrivateFields(copy);
                if (!ids.Add(copy.Id))
                {
                    copy.ShareOriginId = copy.ShareOriginId ?? copy.Id;
                    copy.Id = Guid.NewGuid().ToString("N");
                    ids.Add(copy.Id);
                    result.Conflicts++;
                }
                target.Works.Add(copy);
                fingerprints[fingerprint] = copy;
                result.Added++;
                result.Opened = result.Opened ?? copy;
            }
            return result;
        }

        internal static string Fingerprint(Work w)
        {
            // Provider refreshes are not edits to the sender's hand-written record.
            var copy = new Work { Id = (w.ShareOriginId ?? w.Id).ToLowerInvariant(), Kind = w.Kind, Title = w.Title, Date = w.Date,
                Creator = w.Creator, Form = w.Form, Impression = w.Impression, Notes = w.Notes, Score = w.Score,
                Ratings = w.Ratings, Clips = w.Clips, RecordedAt=w.RecordedAt,RecordedOn=w.RecordedOn,
                Experiences=w.Experiences?.Select(e=>new Experience{Date=e.Date,RecordedAt=e.RecordedAt,RecordedOn=e.RecordedOn,
                    Score=e.Score,Impression=e.Impression,Notes=e.Notes}).ToList() };
            var payload = new SharePayload { Type = "work", Created = "", Works = new List<Work> { copy } };
            using (var json = new MemoryStream())
            {
                Codec().WriteObject(json, payload);
                using (var sha = SHA256.Create())
                    return Convert.ToBase64String(sha.ComputeHash(json.ToArray()));
            }
        }

        internal static void ExportLibrary(Window owner, Library library)
        {
            var dialog = new Window { Owner = owner, Title = "分享作品集", Width = Math.Min(540,SystemParameters.WorkArea.Width), Height = Math.Min(520,SystemParameters.WorkArea.Height-20),
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
            var kinds = Data.Kinds.Select(k => new CheckBox { Content = k, IsChecked = true }).ToArray();
            var score = new CheckBox { Content = "我的评分", IsChecked = true };
            var words = new CheckBox { Content = "我的短评和感想" };
            var platforms = new CheckBox { Content = "平台评分和出处" };
            var excerpts = new CheckBox { Content = "外部评论摘录" };
            var times = new CheckBox { Content = "体验和记录时间" };
            var covers = new CheckBox { Content = "作品封面" };
            var preview = T("", 13, Muted);
            var rows = V();
            var save = Btn("保存 .ystshare…", null, true);
            string[] Kinds() => kinds.Where(b => b.IsChecked == true).Select(b => (string)b.Content).ToArray();
            void Draw()
            {
                var matches = library.Works.Where(w => Kinds().Contains(w.Kind)).ToList();
                preview.Text = "将分享 " + matches.Count + " 条 · " + string.Join(" / ", Kinds().Select(k => k + " " + matches.Count(w => w.Kind == k))) +
                    "\n包含作品名、主创和类别。勾选感想会带上历次文字。请核对封面与摘录的分享权限。个人附件不会发出。";
                rows.Children.Clear();
                foreach (var w in matches.Take(30)) rows.Children.Add(T("《" + w.Title + "》" + (score.IsChecked == true ? " · " + Data.ScoreText(w.Score) : ""), 13));
                if (matches.Count > 30) rows.Children.Add(T("另有 " + (matches.Count - 30) + " 条", 13, Muted));
                save.IsEnabled = matches.Count > 0;
            }
            foreach (var option in kinds.Concat(new[] { score, words, times, platforms, excerpts, covers })) option.Click += (o,e) => Draw();
            var body = new DockPanel { Margin = new Thickness(18) };
            Desk.DockTop(body, V(T("选择要发给朋友的记录", 20, Ink, true), Desk.Wrap(kinds), Desk.Wrap(score, words, times, platforms, excerpts, covers), Gap(preview, 0, 8, 0, 8)));
            DockPanel.SetDock(save, Dock.Bottom);
            body.Children.Add(save);
            body.Children.Add(Scroll(rows));
            dialog.Content = body;
            save.Click += (o,e) =>
            {
                try
                {
                    var matches = CollectionSelection(library, Kinds(), score.IsChecked == true, words.IsChecked == true,
                        platforms.IsChecked == true, excerpts.IsChecked == true, covers.IsChecked == true,times.IsChecked==true);
                    var picker = new SaveFileDialog { FileName = "阅视听-作品集-" + Data.Today + FileExtension,
                        DefaultExt = FileExtension, AddExtension = true, Filter = "阅视听分享包 (*.ystshare)|*.ystshare" };
                    if (picker.ShowDialog(dialog) != true) return;
                    var bytes = Bytes(new SharePayload { Type = "library", Created = Data.Today, Works = matches });
                    Data.AtomicExport(picker.FileName, stream=>stream.Write(bytes,0,bytes.Length),FileExtension);
                    MessageBox.Show(dialog, "已保存 " + matches.Count + " 条。把文件发给朋友，对方在阅视听点「接收分享」。", "分享完成");
                    dialog.Close();
                }
                catch (Exception ex) { Warn(dialog, ex); }
            };
            Draw();
            dialog.ShowDialog();
        }

        internal static bool ExportWork(Window owner, Work work)
        {
            var save = new SaveFileDialog
            {
                FileName = "阅视听-" + SafeName(work.Title) + FileExtension,
                DefaultExt = FileExtension,
                AddExtension = true,
                Filter = "阅视听分享包 (*.ystshare)|*.ystshare"
            };
            if (save.ShowDialog(owner) != true)
                return false;
            var bytes=WorkBytes(work);
            Data.AtomicExport(save.FileName, stream=>stream.Write(bytes,0,bytes.Length),FileExtension);
            return true;
        }

        static string SafeName(string value)
        {
            var s = string.IsNullOrWhiteSpace(value) ? "作品" : value.Trim();
            foreach (var c in Path.GetInvalidFileNameChars())
                s = s.Replace(c, '_');
            return s.Length > 60 ? s.Substring(0, 60) : s;
        }
    }

    static class ShareProtocol
    {
        const string PipeName = "YueShiTing.Share.v1";
        static CancellationTokenSource stop;
        static Task listener;

        internal static void Register()
        {
            try
            {
                var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
                var command = "\"" + exe + "\" \"%1\"";
                using (var scheme = Registry.CurrentUser.CreateSubKey(@"Software\Classes\yst"))
                {
                    scheme.SetValue("", "URL:阅视听分享");
                    scheme.SetValue("URL Protocol", "");
                    using (var icon = scheme.CreateSubKey("DefaultIcon"))
                        icon.SetValue("", "\"" + exe + "\",0");
                    using (var open = scheme.CreateSubKey(@"shell\open\command"))
                        open.SetValue("", command);
                }
                using (var ext = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.ystshare"))
                    ext.SetValue("", "YueShiTing.Share");
                using (var kind = Registry.CurrentUser.CreateSubKey(@"Software\Classes\YueShiTing.Share"))
                {
                    kind.SetValue("", "阅视听分享包");
                    using (var open = kind.CreateSubKey(@"shell\open\command"))
                        open.SetValue("", command);
                }
            }
            catch
            {
                // A portable copy can still use the copy-link and open-file actions when registry writes are unavailable.
            }
        }

        internal static bool Forward(string[] args)
        {
            var value = args == null ? null : args.FirstOrDefault(SharePackage.IsArgument);
            if (!Data.Filled(value))
                return false;
            for (var i = 0; i < 5; i++)
            {
                try
                {
                    using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                    {
                        client.Connect(250);
                        using (var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true })
                            writer.WriteLine(value);
                        return true;
                    }
                }
                catch
                {
                    Thread.Sleep(150);
                }
            }
            return false;
        }

        internal static void Start(Desk desk)
        {
            stop = new CancellationTokenSource();
            listener = Task.Factory.StartNew(() => Listen(desk), TaskCreationOptions.LongRunning);
        }

        internal static void Stop()
        {
            if (stop == null)
                return;
            stop.Cancel();
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(100);
                    using (var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true })
                        writer.WriteLine("");
                }
            }
            catch
            {
            }
            stop.Dispose();
            stop = null;
        }

        static void Listen(Desk desk)
        {
            while (stop != null && !stop.IsCancellationRequested)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                    {
                        server.WaitForConnection();
                        if (stop.IsCancellationRequested)
                            break;
                        using (var reader = new StreamReader(server, Encoding.UTF8))
                        {
                            var value = reader.ReadLine();
                            if (SharePackage.IsArgument(value))
                                desk.Dispatcher.BeginInvoke(new Action(() => desk.ReceiveShareArgument(value)));
                        }
                    }
                }
                catch
                {
                    if (stop == null || stop.IsCancellationRequested)
                        break;
                }
            }
        }
    }
}
