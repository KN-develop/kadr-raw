using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RawDesk
{
    // Legacy develop presets contain one s = {...} or t = {...} assignment.
    // Read a restricted data grammar, including values we cannot apply. Never
    // interpret expressions or scan past a bad token to recover some settings.
    internal static class LegacyPreset
    {
        internal static Dictionary<string,string> Read(string text)
        {
            if(string.IsNullOrEmpty(text) || text.Length>2*1024*1024 || text.IndexOf('\0')>=0)
                throw new InvalidDataException();
            return new Reader(text).Read();
        }

        enum Section { Root, Value, Settings, Other }

        sealed class Reader
        {
            readonly string text;
            readonly Dictionary<string,string> settings=new Dictionary<string,string>(StringComparer.Ordinal);
            int position,entries;
            string title;
            internal Reader(string input) { text=input; }
            char Current { get { return position<text.Length?text[position]:'\0'; } }
            static bool Digit(char ch) { return ch>='0' && ch<='9'; }
            static bool Letter(char ch) { return ch=='_' || (ch>='a' && ch<='z') || (ch>='A' && ch<='Z'); }

            void Skip()
            {
                for(;;)
                {
                    while(char.IsWhiteSpace(Current)) position++;
                    if(Current!='-' || position+1>=text.Length || text[position+1]!='-') return;
                    position+=2;
                    if(Current=='[')
                    {
                        int start=position+1,end=start;
                        while(end<text.Length && text[end]=='=') end++;
                        if(end<text.Length && text[end]=='[')
                        {
                            if(end-start>16) throw new InvalidDataException();
                            string close="]"+text.Substring(start,end-start)+"]";
                            int stop=text.IndexOf(close,end+1,StringComparison.Ordinal);
                            if(stop<0) throw new InvalidDataException();
                            position=stop+close.Length;
                            continue;
                        }
                    }
                    while(Current!='\0' && Current!='\n' && Current!='\r') position++;
                }
            }

            bool Take(char ch)
            {
                Skip();
                if(Current!=ch) return false;
                position++;
                return true;
            }

            void Need(char ch) { if(!Take(ch)) throw new InvalidDataException(); }

            string Identifier()
            {
                int start=position;
                if(!Letter(Current)) throw new InvalidDataException();
                do { position++; } while(Letter(Current) || Digit(Current));
                if(position-start>128) throw new InvalidDataException();
                return text.Substring(start,position-start);
            }

            string Quoted()
            {
                char quote=Current;
                if(quote!='\'' && quote!='"') throw new InvalidDataException();
                position++;
                var value=new StringBuilder();
                while(Current!=quote)
                {
                    if(Current=='\0' || Current=='\n' || Current=='\r') throw new InvalidDataException();
                    char ch=text[position++];
                    if(ch=='\\')
                    {
                        if(Current=='\0') throw new InvalidDataException();
                        ch=text[position++];
                        switch(ch)
                        {
                            case '\\': case '"': case '\'': break;
                            case 'n': ch='\n'; break;
                            case 't': ch='\t'; break;
                            case 'r': ch='\r'; break;
                            case 'f': ch='\f'; break;
                            case 'a': ch='\a'; break;
                            case 'b': ch='\b'; break;
                            case 'v': ch='\v'; break;
                            default: throw new InvalidDataException();
                        }
                    }
                    value.Append(ch);
                }
                position++;
                return value.ToString();
            }

            string Number()
            {
                int start=position;
                if(Current=='-' || Current=='+') position++;
                while(Digit(Current)) position++;
                if(Current=='.')
                {
                    position++;
                    while(Digit(Current)) position++;
                }
                if(Current=='e' || Current=='E')
                {
                    position++;
                    if(Current=='-' || Current=='+') position++;
                    while(Digit(Current)) position++;
                }
                if(position-start>64) throw new InvalidDataException();
                string token=text.Substring(start,position-start);
                double value;
                if(!double.TryParse(token,NumberStyles.Float,CultureInfo.InvariantCulture,out value) ||
                    double.IsInfinity(value) || double.IsNaN(value)) throw new InvalidDataException();
                return token;
            }

            string Scalar()
            {
                if(Current=='"' || Current=='\'') return Quoted();
                if(!Letter(Current)) return Number();
                string token=Identifier();
                if(token!="true" && token!="false") throw new InvalidDataException();
                return token;
            }

            static bool CurveKey(string key)
            {
                return key=="ToneCurveRed" || key=="ToneCurveGreen" || key=="ToneCurveBlue" ||
                    key=="ToneCurve" || key=="ToneCurvePV2012" || key=="ToneCurvePV2012Red" ||
                    key=="ToneCurvePV2012Green" || key=="ToneCurvePV2012Blue";
            }

            string Curve()
            {
                Need('{');
                var values=new List<string>();
                while(!Take('}'))
                {
                    if(values.Count>=512) throw new InvalidDataException();
                    values.Add(Number());
                    if(!Take(',') && !Take(';')) { Need('}'); break; }
                }
                if(values.Count<4 || values.Count%2!=0) throw new InvalidDataException();
                return string.Join(", ",values);
            }

            string Key()
            {
                if(Take('['))
                {
                    Skip();
                    string key=Quoted();
                    if(key.Length==0 || key.Length>128) throw new InvalidDataException();
                    Need(']'); Need('=');
                    return key;
                }
                if(!Letter(Current)) return null;
                int start=position;
                string name=Identifier();
                if(Take('=')) return name;
                position=start; // May be a positional boolean in an ignored array.
                return null;
            }

            void Table(Section section,int depth)
            {
                if(depth>24) throw new InvalidDataException();
                Need('{');
                var keys=new HashSet<string>(StringComparer.Ordinal);
                while(!Take('}'))
                {
                    if(++entries>65536) throw new InvalidDataException();
                    string key=Key();
                    if(key==null?section!=Section.Other:!keys.Add(key)) throw new InvalidDataException();
                    Skip();
                    if(section==Section.Root && key=="value") Table(Section.Value,depth+1);
                    else if(section==Section.Root && key=="title") title=Quoted();
                    else if(section==Section.Root && key=="type")
                    {
                        if(Quoted()!="Develop") throw new InvalidDataException();
                    }
                    else if(section==Section.Value && key=="settings") Table(Section.Settings,depth+1);
                    else if(section==Section.Settings && CurveKey(key)) settings.Add(key,Curve());
                    else
                    {
                        string value;
                        if(Current=='{')
                        {
                            // Local masks and other nested adjustments must
                            // stay visible to the caller as unsupported keys.
                            Table(Section.Other,depth+1);
                            value="{}";
                        }
                        else value=Scalar();
                        if(section==Section.Settings) settings.Add(key,value);
                    }
                    if(!Take(',') && !Take(';')) { Need('}'); break; }
                }
            }

            internal Dictionary<string,string> Read()
            {
                if(Current=='\ufeff') position++;
                Skip();
                string root=Identifier();
                if(root!="s" && root!="t") throw new InvalidDataException();
                Need('=');
                Table(Section.Root,1);
                Take(';');
                Skip();
                if(position!=text.Length || settings.Count==0) throw new InvalidDataException();
                if(!string.IsNullOrWhiteSpace(title) && !settings.ContainsKey("Name")) settings.Add("Name",title);
                return settings;
            }
        }
    }
}
