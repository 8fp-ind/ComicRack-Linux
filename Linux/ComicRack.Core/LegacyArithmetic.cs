using System.Globalization;

namespace ComicRack.Linux.Core;

/// <summary>Bounded arithmetic subset of legacy Calc. Never evaluates Python or other executable code.</summary>
public static class LegacyArithmetic
{
    public static decimal Evaluate(string expression)
    {
        if(expression.Length>4096)throw new ArgumentException("Calculation is too long.");
        int index=0,operations=0;
        void Space(){while(index<expression.Length&&char.IsWhiteSpace(expression[index]))index++;}
        bool Take(char c){Space();if(index>=expression.Length||expression[index]!=c)return false;index++;return true;}
        void Count(){if(++operations>512)throw new ArgumentException("Calculation is too complex.");}
        decimal Factor(int depth){
            if(depth>32)throw new ArgumentException("Calculation nesting limit.");
            Count();
            if(Take('+'))return Factor(depth+1);
            if(Take('-'))return -Factor(depth+1);
            if(Take('(')){decimal x=Sum(depth+1);if(!Take(')'))throw new ArgumentException("Missing closing parenthesis.");return x;}
            Space();int start=index;
            while(index<expression.Length&&(char.IsAsciiDigit(expression[index])||expression[index]=='.'))index++;
            if(start==index||!decimal.TryParse(expression.AsSpan(start,index-start),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var n))throw new ArgumentException("Expected a decimal number.");
            return n;
        }
        decimal Product(int depth){
            decimal x=Factor(depth);
            while(true){
                if(Take('*')){Count();x*=Factor(depth);}
                else if(Take('/')){Count();x/=Factor(depth);}
                else if(Take('%')){Count();x%=Factor(depth);}
                else return x;
            }
        }
        decimal Sum(int depth){
            decimal x=Product(depth);
            while(true){
                if(Take('+')){Count();x+=Product(depth);}
                else if(Take('-')){Count();x-=Product(depth);}
                else return x;
            }
        }
        decimal result=Sum(0);Space();
        if(index!=expression.Length)throw new ArgumentException("Only decimal arithmetic, parentheses and + - * / % are supported.");
        return result;
    }
}
