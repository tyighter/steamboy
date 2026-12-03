using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FakeSteam.Presentation;

// Interpret the small expression language used by Wallpaper Engine's property conditions.
// Unknown expressions remain visible; wallpaper files never execute code in the launcher.
internal static class WallpaperOptionCondition
{
    public static bool Visible(string condition,IReadOnlyDictionary<string,object> values){
        if(string.IsNullOrWhiteSpace(condition))return true;
        try{return new Parser(condition,values).Read();}catch(FormatException){return true;}
    }
    private sealed class Parser
    {
        private readonly string[] tokens;private int position;
        private readonly IReadOnlyDictionary<string,object> values;
        public Parser(string expression,IReadOnlyDictionary<string,object> values){
            this.values=values;
            if(expression.Length>2048)throw new FormatException();
            var matches=Regex.Matches(expression,"\\s*(\\&\\&|\\|\\||==|!=|<=|>=|[()!<>]|-?\\d+(?:\\.\\d+)?|'[^']*'|\"[^\"]*\"|[A-Za-z_][A-Za-z_0-9.]*)");
            if(string.Concat(matches.Select(m=>m.Value)).Trim()!=expression.Trim())throw new FormatException();
            tokens=matches.Select(m=>m.Groups[1].Value).ToArray();
        }
        public bool Read(){var value=Or();if(position!=tokens.Length)throw new FormatException();return Truth(value);}
        private object? Or(){var left=And();while(Take("||")){var right=And();left=Truth(left)||Truth(right);}return left;}
        private object? And(){var left=Compare();while(Take("&&")){var right=Compare();left=Truth(left)&&Truth(right);}return left;}
        private object? Compare(){
            var left=Unary();if(position>=tokens.Length||tokens[position] is not ("==" or "!=" or "<" or ">" or "<=" or ">="))return left;
            var op=tokens[position++];var right=Unary();
            var comparison=double.TryParse(Convert.ToString(left,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out var a)&&double.TryParse(Convert.ToString(right,CultureInfo.InvariantCulture),NumberStyles.Float,CultureInfo.InvariantCulture,out var b)
                ? a.CompareTo(b) : string.Compare(Convert.ToString(left,CultureInfo.InvariantCulture),Convert.ToString(right,CultureInfo.InvariantCulture),StringComparison.OrdinalIgnoreCase);
            return op switch{"=="=>comparison==0,"!="=>comparison!=0,"<"=>comparison<0,">"=>comparison>0,"<="=>comparison<=0,_=>comparison>=0};
        }
        private object? Unary(){
            if(Take("!"))return !Truth(Unary());
            if(Take("(")){var value=Or();if(!Take(")"))throw new FormatException();return value;}
            if(position>=tokens.Length)throw new FormatException();var token=tokens[position++];
            if(token.StartsWith('\'')||token.StartsWith('"'))return token[1..^1];
            if(bool.TryParse(token,out var boolean))return boolean;
            if(double.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out var number))return number;
            var key=token.EndsWith(".value",StringComparison.Ordinal)?token[..^6]:token;
            if(!values.TryGetValue(key,out var result))throw new FormatException();
            return result is JsonElement json ? json.ValueKind switch{JsonValueKind.True=>true,JsonValueKind.False=>false,JsonValueKind.Number=>json.GetDouble(),JsonValueKind.String=>json.GetString(),_=>null}:result;
        }
        private bool Take(string token){if(position>=tokens.Length||tokens[position]!=token)return false;position++;return true;}
        private static bool Truth(object? value)=>value switch{bool b=>b,null=>false,double n=>n!=0,string s=>s!=""&&s!="0"&&!s.Equals("false",StringComparison.OrdinalIgnoreCase),_=>true};
    }
}
