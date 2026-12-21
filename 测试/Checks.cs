using System;
using System.Linq;
namespace Journal {
    static class Checks {
        static void Require(bool ok, string label) {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("PASS " + label);
        }
        [STAThread] static void Main(string[] args) {
            var cover = UI.LibraryArt.Value;
            Require(cover.IsFrozen && cover.ImageSource.Width > 0 && cover.Stretch == System.Windows.Media.Stretch.UniformToFill, "offline library cover");
            var list = Shelves.ReadImported(args[0]);
            Require(list.Rows.Count == 2 && list.Rows[0].Value.Title == "末班车经过春天", "sample import and order");
            Require(Catalog.DirectoryPeople().Any(h => h.Id == "Q25191"), "embedded director credits");
            Require(!Assets.Loaded, "clean install without optional charts");
            Require(Desk.BuildNumber("v1.29.0-preview.10") > Desk.BuildNumber("v1.29.0-preview.9"), "numeric preview ordering");
            Require(!PublicCatalogHandler.Allowed(new Uri("https://example.org/private")), "unknown data host blocked");
            Require(Sharing.BlueskyText("示例", new[]{"https://neodb.social/book/6HEM4B7Qn0zt5Qb1eZpzag?private=1"}) == "示例", "no private query in share text");
        }
    }
}
