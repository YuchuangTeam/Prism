using System.Globalization;
using System.Numerics;

namespace Prism;

// Integers remain exact above Decimal.MaxValue. Reject excessive powers before
// allocating the result, including nested exponents.
internal readonly struct Number {
    readonly BigInteger whole;
    readonly decimal? fraction;
    static CultureInfo Invariant=>CultureInfo.InvariantCulture;
    Number(BigInteger value){
        if(value.GetBitLength()>13608)throw new OverflowException();
        whole=value;
    }
    Number(decimal value){
        if(value==decimal.Truncate(value))whole=new BigInteger(value);
        else fraction=value;
    }
    public static implicit operator Number(decimal x)=>new(x);
    public decimal Value=>fraction??(decimal)whole;
    public override string ToString()=>fraction?.ToString("G29",Invariant)??whole.ToString(Invariant);
    static bool Ints(Number a,Number b)=>a.fraction==null&&b.fraction==null;
    public static Number operator -(Number x)=>x.fraction==null?new Number(-x.whole):-x.Value;
    public static Number operator +(Number a,Number b)=>Ints(a,b)?new Number(a.whole+b.whole):a.Value+b.Value;
    public static Number operator -(Number a,Number b)=>a+(-b);
    public static Number operator *(Number a,Number b)=>Ints(a,b)?new Number(a.whole*b.whole):a.Value*b.Value;
    public static Number operator /(Number a,Number b){
        if(Ints(a,b)&&a.whole%b.whole==0)return new Number(a.whole/b.whole);
        return a.Value/b.Value;
    }
    public static Number DivMod(Number a,Number b,bool mod){
        if(Ints(a,b)){
            var q=BigInteger.DivRem(a.whole,b.whole,out var r);
            if(!r.IsZero&&r.Sign!=b.whole.Sign){q--;r+=b.whole;}
            return new Number(mod?r:q);
        }
        var x=a.Value;var y=b.Value;
        if(!mod)return decimal.Floor(x/y);
        var rem=x%y;
        return rem!=0&&Math.Sign(rem)!=Math.Sign(y)?rem+y:rem;
    }
    public Number Round(int places,bool even){
        if(places>=0){
            if(fraction==null||places>=28)return this;
            return decimal.Round(fraction.Value,places,even?MidpointRounding.ToEven:MidpointRounding.AwayFromZero);
        }
        // For negative places the midpoint is integral. A nonzero fractional
        // part can only change a tie, and the whole part need not fit decimal.
        var number=fraction is {} value?new BigInteger(value):whole;
        if(number.IsZero)return 0m;
        var unit=BigInteger.Pow(10,-places);
        var quotient=BigInteger.DivRem(BigInteger.Abs(number),unit,out var remainder);
        int side=(remainder*2).CompareTo(unit);
        if(side>0||side==0&&(!even||!quotient.IsEven||fraction!=null))quotient++;
        return new Number(number.Sign*quotient*unit);
    }
    public Number Pow(Number exp){
        var y=exp.Value;
        if(fraction==null&&y>=0&&decimal.Truncate(y)==y){
            if(y>13608||Math.Max(0,BigInteger.Abs(whole).GetBitLength()-1)*y>13608)throw new OverflowException();
            return new Number(BigInteger.Pow(whole,(int)y));
        }
        return (decimal)Math.Pow((double)Value,(double)y);
    }
    public static Number Parse(string text){
        var parts=text.Split('e','E');
        if(!parts[0].Contains('.')&&BigInteger.TryParse(parts[0],NumberStyles.None,Invariant,out var n)){
            if(parts.Length==1)return new Number(n);
            if(int.TryParse(parts[1],NumberStyles.AllowLeadingSign,Invariant,out int power)&&power is >=0 and <=4096)
                return new Number(n*BigInteger.Pow(10,power));
        }
        return decimal.TryParse(text,NumberStyles.Float,Invariant,out var value)?value:throw new OverflowException();
    }
}
