namespace Journal
{
    static partial class Catalog
    {
        // Mirror the persisted MatchItem only. Search hints and transient identity evidence
        // must stay out of the shared catalog index. Aliases is the only mutable member.
        internal static MatchItem LibraryItemCopy(MatchItem m) => new MatchItem
        {
            Key = m.Key, Name = m.Name, Original = m.Original, Kind = m.Kind, Form = m.Form,
            Who = m.Who, Year = m.Year, Pic = m.Pic, Bgm = m.Bgm, Imdb = m.Imdb,
            Douban = m.Douban, SourceDay = m.SourceDay, Community = m.Community,
            CommunityVotes = m.CommunityVotes, Aliases = (string[])m.Aliases?.Clone(),
            MusicGroup = m.MusicGroup, Recording = m.Recording, NeoWork = m.NeoWork,
            ChineseName = m.ChineseName, Wikidata = m.Wikidata, Discogs = m.Discogs,
            Goodreads = m.Goodreads, Ol = m.Ol, Isbn = m.Isbn, Rym = m.Rym, Anilist = m.Anilist,
            Publisher = m.Publisher, Translator = m.Translator, Binding = m.Binding,
            BookWork = m.BookWork, NeoBook = m.NeoBook, CollectionName = m.CollectionName,
            CollectionId = m.CollectionId, Storefront = m.Storefront, CollectionArtist = m.CollectionArtist
        };
    }
}
