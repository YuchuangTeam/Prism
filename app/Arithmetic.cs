namespace Prism;

// Closed grammar: no runtime evaluation, identifiers or object access.
internal sealed class Arithmetic(string source) {
    int pos;
    static InvalidDataException Invalid()=>new(T("算式无效或结果超出范围。","Invalid expression or result out of range."));
    public static string Evaluate(string source){
        if(source.Length is 0 or >512)throw Invalid();
        try{
            var parser=new Arithmetic(source);
            var value=parser.Sum();
            parser.Space();
            if(parser.pos!=source.Length)throw Invalid();
            return value.ToString();
        }catch(DivideByZeroException){throw new InvalidDataException(T("不能除以零。","Cannot divide by zero."));}
        catch(ArithmeticException){throw Invalid();}
    }
    void Space(){while(pos<source.Length&&char.IsWhiteSpace(source[pos]))pos++;}
    bool Eat(string s){
        Space();
        if(!source.AsSpan(pos).StartsWith(s,StringComparison.Ordinal))return false;
        pos+=s.Length;return true;
    }
    Number Sum(){
        Number x=Product();
        while(true){
            if(Eat("+"))x+=Product();
            else if(Eat("-"))x-=Product();
            else return x;
        }
    }
    Number Product(){
        Number x=Unary();
        while(true){
            if(Eat("*"))x*=Unary();
            else if(Eat("//"))x=Number.DivMod(x,Unary(),false);
            else if(Eat("/"))x/=Unary();
            else if(Eat("%"))x=Number.DivMod(x,Unary(),true);
            else return x;
        }
    }
    Number Unary(){
        if(Eat("-"))return -Unary();
        if(Eat("+"))return Unary();
        Number x=Value();
        if(!Eat("^")&&!Eat("**"))return x;
        return x.Pow(Unary());
    }
    Number Value(){
        if(Eat("(")){var x=Sum();if(!Eat(")"))throw Invalid();return x;}
        int start=pos;
        if(pos<source.Length&&char.IsAsciiLetter(source[pos]))while(pos<source.Length&&(char.IsAsciiLetterOrDigit(source[pos])||source[pos]=='_'))pos++;
        if(pos!=start){
            string op=source[start..pos].ToLowerInvariant();
            if(op=="pi")return 3.1415926535897932384626433833m;
            if(op=="e")return 2.7182818284590452353602874714m;
            if(!Eat("("))throw Invalid();
            var first=Sum();
            if(op is "round" or "round_even"){
                decimal places=Eat(",")?Sum().Value:0;
                if(!Eat(")")||places!=decimal.Truncate(places)||places is < -4096 or >4096)throw Invalid();
                return first.Round((int)places,op=="round_even");
            }
            decimal arg=first.Value;
            if(!Eat(")"))throw Invalid();
            double x=(double)arg;
            return op switch {
                "sqrt"=>(decimal)Math.Sqrt(x),"abs"=>Math.Abs(arg),
                "floor"=>Math.Floor(arg),"ceil"=>Math.Ceiling(arg),"sin"=>(decimal)Math.Sin(x),
                "cos"=>(decimal)Math.Cos(x),"tan"=>(decimal)Math.Tan(x),"ln" or "log"=>(decimal)Math.Log(x),
                "log10"=>(decimal)Math.Log10(x),"exp"=>(decimal)Math.Exp(x),_=>throw Invalid()
            };
        }
        while(pos<source.Length&&(char.IsAsciiDigit(source[pos])||source[pos]=='.'))pos++;
        if(pos<source.Length&&source[pos] is 'e' or 'E'){
            pos++;
            if(pos<source.Length&&source[pos] is '+' or '-')pos++;
            while(pos<source.Length&&char.IsAsciiDigit(source[pos]))pos++;
        }
        return Number.Parse(source[start..pos]);
    }
}
