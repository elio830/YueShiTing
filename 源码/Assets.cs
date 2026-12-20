using System;
using System.IO;
using System.Collections.Generic;
namespace Journal {
 static class Assets {
    internal static bool Has(string key)=>data.ContainsKey(key);
    static readonly Dictionary<string,byte[]> data=new Dictionary<string,byte[]>();
    internal static bool Loaded=>data.ContainsKey("ClassicCharts") && data.ContainsKey("Selections");
    static Assets(){
            Read("LibraryCover","馆藏封面.jpg",265179,"bc405ff174e845949f44c67e1925cfb8b5332063d4cd95bd492ef7aae1b3a4ae");
            Read("ClassicCharts","经典榜单.tsv",342932,"840deb73aa11721c1d563c076d8e12052526db29a6ab18964c08dcd4240f98c7");
            Read("Selections","选集.tsv",58848,"27b08071af7ef43ef24204fd166897cb682214e22d0f8602f033891ed038c9eb");
            Read("BFI2022","BFI2022.tsv",26966,"11ec05b4bd1c2c32f1b04cbc9b783a56c6dad07be175631d054199eb111f8da4");
            Read("BookAuthors","作者作品.idx",7817,"053dc5de998ce69f3aebfa76cd9696061b04c13a152a02a098658606eb6faed9");
            Read("RYMChart","RYM-chart.idx",230642,"77a5be4d67be878350d9d1ceedd17d2f01cefdc56f4b1ba978915d942bdb7f64");
            Read("RYMStudy2","RYM-study2.idx",168724,"2598910d1424f063c31d2bc895678e4c21e322abfdfba269eb0c6f8535697a4e");
            Read("AnimeTitles","Anime.idx",1207663,"8012b9d0e4f7e43bf1dd6b4c9b985342b24869697121c03a1925d043e7894cdc");
            Read("JayDirectory","周杰伦目录.json",95276,"ce225794f8cf286bb10a95854d54b8779a434c602be93f75b7b792e91b0d6533");
        if(!Loaded){data.Remove("ClassicCharts");data.Remove("Selections");}
    }
    static void Read(string key,string name,int length,string hash){
        try{var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"本地目录",name);
            if(!File.Exists(path)||new FileInfo(path).Length!=length)return;
            var bytes=File.ReadAllBytes(path);
            using(var sha=System.Security.Cryptography.SHA256.Create())if(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant()==hash)data[key]=bytes;
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static Stream Open(string key)=>data.TryGetValue(key,out var bytes)?new MemoryStream(bytes,false):new MemoryStream(key=="JayDirectory"?System.Text.Encoding.UTF8.GetBytes("{\"results\":[]}"):Array.Empty<byte>(),false);
 }
}