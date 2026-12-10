using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media;

namespace Palette {
    public sealed class Swatch {
        public string id { get; set; }
        public string name { get; set; }
        public string pinyin { get; set; }
        public string romaji { get; set; }
        public string hex { get; set; }
        public int[] rgb { get; set; }
        public int[] cmyk { get; set; }
        public Dictionary<string,string> shades { get; set; }
        public string Latin { get { return pinyin ?? romaji; } }
        internal string Family, FoldedName, FoldedLatin;
        internal SolidColorBrush Brush;
        internal PerceptualColor Tone;
    }
    public sealed class Collection {
        public string slug { get; set; }
        public string title { get; set; }
        public List<Swatch> colors { get; set; }
    }
    public sealed class Catalog {
        public List<Collection> collections { get; set; }
        internal static readonly string[] Families={"赤","橙","红","黄","绿","青","蓝","紫","黑","白","灰","褐","粉"};
        internal static readonly string[] Levels={"50","100","200","300","400","500","600","700","800","900","950"};
        internal static Catalog Load() {
            using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("colors.json"))
            using (var reader=new StreamReader(stream,Encoding.UTF8)) {
                var library=new JavaScriptSerializer().Deserialize<Catalog>(reader.ReadToEnd());
                foreach (var c in library.collections.SelectMany(p=>p.colors)) {
                    c.Tone=PerceptualColor.FromRgb(c.rgb[0],c.rgb[1],c.rgb[2]);
                    c.Family=c.Tone.Family();
                    c.FoldedName=Search.Fold(c.name);
                    c.FoldedLatin=Search.Fold(c.Latin);
                    c.Brush=new SolidColorBrush(Color.FromRgb((byte)c.rgb[0],(byte)c.rgb[1],(byte)c.rgb[2]));
                    c.Brush.Freeze();
                }
                return library;
            }
        }
    }
    internal sealed class Hit {
        public Swatch Color {get;set;}
        public string Why {get;set;}
        public string HexLabel {get{return Color.hex.ToUpperInvariant();}}
        public Brush Paint {get{return Color.Brush;}}
        public string Roman {get{return Color.Latin;}}
        public string Name {get{return Color.name;}}
        public int Rank;
    }
    internal static class Search {
        static readonly Regex Hex=new Regex(@"^(?:hex\s*[:=]?\s*)?#?([0-9a-f]{6})$",RegexOptions.IgnoreCase);
        static readonly Regex Shade=new Regex(@"^(?:(?:色阶|shade)\s*[:=]?\s*)?(50|[1-9]00|950)(?:\s*[:=/\s]\s*#?([0-9a-f]{6}))?$",RegexOptions.IgnoreCase);
        static readonly Regex ShadeColor=new Regex(@"^(?:色阶|shade)\s*[:=]?\s*#?([0-9a-f]{6})$",RegexOptions.IgnoreCase);
        static readonly Regex Channels=new Regex(@"^(?:(rgb|cmyk)\s*[:=]?\s*)?(\()?\s*(\d{1,3}%?(?:(?:\s*[,/]\s*|\s+)\d{1,3}%?){2,3})\s*(\))?$",RegexOptions.IgnoreCase);
        internal static string Fold(string s) {
            var b=new StringBuilder();
            string normalized=(s??"").ToLowerInvariant().Normalize(NormalizationForm.FormKD).Replace("u\u0308","v");
            foreach(char ch in normalized)
                if(char.IsLetterOrDigit(ch)) b.Append(ch);
            return b.ToString();
        }
        static bool Subsequence(string text,string query) {
            int j=0;
            foreach(var ch in text) if(ch==query[j] && ++j==query.Length) return true;
            return false;
        }
        static Hit Match(Swatch c,string why,int rank) {return new Hit{Color=c,Why=why,Rank=rank};}
        internal static List<Hit> Find(Collection source,string family,string input) {
            string q=(input??"").Normalize(NormalizationForm.FormKC).Trim();
            var colors=source.colors.Where(c=>family==null || c.Family==family);
            if(q.Length==0) return colors.Select(c=>Match(c,c.Family+"色系",0)).ToList();
            var components=Channels.Match(q);
            if(components.Success) {
                var fields=Regex.Split(components.Groups[3].Value,@"\s*[,/]\s*|\s+");
                string mode=fields.Length==3?"RGB":"CMYK";
                if(components.Groups[2].Success!=components.Groups[4].Success ||
                   components.Groups[1].Success && !string.Equals(components.Groups[1].Value,mode,StringComparison.OrdinalIgnoreCase) ||
                   mode=="RGB" && fields.Any(f=>f.EndsWith("%"))) return new List<Hit>();
                var numbers=fields.Select(f=>int.Parse(f.TrimEnd('%'),CultureInfo.InvariantCulture)).ToArray();
                return colors.Where(c=>(mode=="RGB"?c.rgb:c.cmyk).SequenceEqual(numbers)).Select(c=>Match(c,mode,0)).ToList();
            }
            var level=Shade.Match(q);
            if(level.Success) {
                var key=level.Groups[1].Value;
                var value="#"+level.Groups[2].Value;
                return colors.Where(c=>!level.Groups[2].Success || string.Equals(c.shades[key],value,StringComparison.OrdinalIgnoreCase))
                    .Select(c=>Match(c,"色阶 "+key+"  "+c.shades[key].ToUpperInvariant(),0)).ToList();
            }
            var shadeOnly=ShadeColor.Match(q);
            var hex=shadeOnly.Success?shadeOnly:Hex.Match(q);
            if(hex.Success) {
                var value="#"+hex.Groups[1].Value;
                var result=new List<Hit>();
                foreach(var c in colors) {
                    bool direct=!shadeOnly.Success && string.Equals(c.hex,value,StringComparison.OrdinalIgnoreCase);
                    var levels=Catalog.Levels.Where(k=>string.Equals(c.shades[k],value,StringComparison.OrdinalIgnoreCase)).ToArray();
                    if(direct || levels.Length>0) {
                        var reason = levels.Length>0 ? "色阶 "+string.Join(" / ",levels)+"  "+value.ToUpperInvariant() : "";
                        if(direct) reason = reason.Length>0 ? "HEX · "+reason : "HEX";
                        result.Add(Match(c,reason,direct?0:1));
                    }
                }
                return result.OrderBy(m=>m.Rank).ToList();
            }
            string term=Fold(q);
            if(term.Length==0 || term.Any(char.IsDigit) || q.StartsWith("#") || Regex.IsMatch(q,@"^(?:rgb|cmyk|hex|shade|色阶)\b",RegexOptions.IgnoreCase)) return new List<Hit>();
            var matches=new List<Hit>();
            foreach(var c in colors) {
                var keys=new[]{c.FoldedName,c.FoldedLatin};
                int rank=keys.Any(k=>k==term)?0:keys.Any(k=>k.StartsWith(term,StringComparison.Ordinal))?1:
                    keys.Any(k=>k.Contains(term))?2:keys.Any(k=>Subsequence(k,term))?3:4;
                if(rank<4) matches.Add(Match(c,c.Family+"色系",rank));
            }
            return matches.OrderBy(m=>m.Rank).ToList();
        }
    }
    internal sealed class PaletteState {
        internal readonly Catalog Library;
        internal int Module;
        internal string Family, Query="";
        internal Swatch Selected;
        internal List<Hit> AiHits {get;private set;}
        internal int SearchVersion {get;private set;}
        void InvalidateSearch(){AiHits=null;SearchVersion++;}
        internal void ClearRecommendations(){InvalidateSearch();Changed();}
        internal void ShowRecommendations(List<Hit> hits){AiHits=hits;Changed();}
        internal Collection Current {get{return Library.collections[Module];}}
        internal event Action Changed=delegate{};
        internal PaletteState(Catalog library){Library=library;}
        internal void SetModule(int index) {
            if(index==Module)return;
            InvalidateSearch();Module=index; Family=null; Query=""; Changed();
        }
        internal void SetFilter(string family){InvalidateSearch();Family=family;Changed();}
        internal void SetQuery(string query){if(Query!=query){InvalidateSearch();Query=query;Changed();}}
        internal void Pick(Swatch color){if(Current.colors.Contains(color)){Selected=color;Changed();}}
        internal void Reset(){InvalidateSearch();Query="";Family=null;Changed();}
        internal bool IsHome {get{return AiHits==null && Family==null && string.IsNullOrWhiteSpace(Query);}}
    }
}
