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
        bool TakePair(char c){Space();if(index+1>=expression.Length||expression[index]!=c||expression[index+1]!=c)return false;index+=2;return true;}
        void Count(){if(++operations>512)throw new ArgumentException("Calculation is too complex.");}
        decimal Factor(int depth){
            if(depth>32)throw new ArgumentException("Calculation nesting limit.");
            Count();
            if(Take('+'))return Factor(depth+1);
            if(Take('-'))return -Factor(depth+1);
            decimal n;
            if(Take('(')){n=Sum(depth+1);if(!Take(')'))throw new ArgumentException("Missing closing parenthesis.");}
            else if(index<expression.Length&&char.IsAsciiLetter(expression[index])){
                int start=index;
                while(index<expression.Length&&char.IsAsciiLetter(expression[index]))index++;
                string function=expression[start..index];
                if(!Take('('))throw new ArgumentException("Expected function arguments.");
                var args=new List<decimal>{Sum(depth+1)};
                while(Take(',')){
                    if(args.Count>=16)throw new ArgumentException("Too many calculation arguments.");
                    args.Add(Sum(depth+1));
                }
                if(!Take(')'))throw new ArgumentException("Missing closing function parenthesis.");
                n=function switch{
                    "abs" when args.Count==1=>Math.Abs(args[0]),
                    "int" or "trunc" when args.Count==1=>decimal.Truncate(args[0]),
                    "float" when args.Count==1=>args[0],
                    "floor" when args.Count==1=>decimal.Floor(args[0]),
                    "ceil" when args.Count==1=>decimal.Ceiling(args[0]),
                    "min"=>args.Min(),
                    "max"=>args.Max(),
                    "round" when args.Count==1=>decimal.Round(args[0],0,MidpointRounding.AwayFromZero),
                    "round" when args.Count==2&&args[1]==decimal.Truncate(args[1])&&args[1]>=0&&args[1]<=28=>decimal.Round(args[0],(int)args[1],MidpointRounding.AwayFromZero),
                    _=>throw new ArgumentException("Unsupported calculation function or argument count: "+function)
                };
            }
            else {
                Space();int start=index;
                while(index<expression.Length&&(char.IsAsciiDigit(expression[index])||expression[index]=='.'))index++;
                if(start==index||!decimal.TryParse(expression.AsSpan(start,index-start),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out n))throw new ArgumentException("Expected a decimal number.");
            }
            if(!TakePair('*'))return n;
            decimal exponent=Factor(depth+1);
            if(exponent!=decimal.Truncate(exponent)||exponent < -64||exponent > 64)throw new ArgumentException("Power requires an integer exponent between -64 and 64.");
            int power=(int)exponent;
            decimal result=1m;
            // Multiply at most 64 times; overflow and division by zero fail safely.
            if(power<0){n=1m/n;power=-power;}
            for(int i=0;i<power;i++){Count();result*=n;}
            return result;
        }
        decimal Product(int depth){
            decimal x=Factor(depth);
            while(true){
                if(Take('*')){Count();x*=Factor(depth);}
                else if(TakePair('/')){Count();x=decimal.Floor(x/Factor(depth));}
                else if(Take('/')){Count();x/=Factor(depth);}
                else if(Take('%')){Count();decimal y=Factor(depth);decimal remainder=x%y;x=remainder!=0&&Math.Sign(remainder)!=Math.Sign(y)?remainder+y:remainder;}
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
        if(index!=expression.Length)throw new ArgumentException("Only decimal arithmetic and approved numeric functions are supported.");
        return result;
    }
}
