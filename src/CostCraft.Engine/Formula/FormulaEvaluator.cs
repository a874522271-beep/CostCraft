using System.Globalization;
using System.Text;

namespace CostCraft.Engine.Formula;

public readonly record struct FormulaResult(bool Success, decimal Value, string? ErrorMessage);

/// <summary>
/// Pure decimal recursive-descent formula evaluator for fee programs and measure bases.
/// Supports +, -, *, /, unary +/-, parentheses, numeric literals, and case-insensitive variable names.
/// </summary>
public static class FormulaEvaluator
{
    public static IReadOnlyList<string> ExtractVariables(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return Array.Empty<string>();

        var vars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < expression.Length)
        {
            var ch = expression[i];
            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i;
                while (i < expression.Length && (char.IsLetterOrDigit(expression[i]) || expression[i] == '_'))
                    i++;
                vars.Add(expression[start..i].ToUpperInvariant());
            }
            else
            {
                i++;
            }
        }
        return vars.ToList();
    }

    public static FormulaResult Evaluate(string? expression, IReadOnlyDictionary<string, decimal> variables)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return new FormulaResult(true, 0m, null);

        try
        {
            var tokens = Tokenize(expression);
            if (tokens.Count == 0)
                return new FormulaResult(true, 0m, null);

            var parser = new Parser(tokens, variables);
            var value = parser.ParseExpression();
            if (!parser.IsAtEnd)
                return new FormulaResult(false, 0m, $"公式存在未解析的后缀内容: '{parser.Peek().Text}'");

            return new FormulaResult(true, value, null);
        }
        catch (FormulaException ex)
        {
            return new FormulaResult(false, 0m, ex.Message);
        }
        catch (OverflowException)
        {
            return new FormulaResult(false, 0m, "公式计算溢出");
        }
    }

    private enum TokenType
    {
        Number,
        Identifier,
        Plus,
        Minus,
        Star,
        Slash,
        LParen,
        RParen
    }

    private readonly record struct Token(TokenType Type, string Text, decimal NumberValue = 0m);

    private sealed class FormulaException(string message) : Exception(message);

    private static List<Token> Tokenize(string expr)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < expr.Length)
        {
            var ch = expr[i];
            if (char.IsWhiteSpace(ch))
            {
                i++;
                continue;
            }

            if (char.IsDigit(ch) || ch == '.')
            {
                var sb = new StringBuilder();
                var dotCount = 0;
                while (i < expr.Length && (char.IsDigit(expr[i]) || expr[i] == '.'))
                {
                    if (expr[i] == '.')
                    {
                        dotCount++;
                        if (dotCount > 1)
                            throw new FormulaException("无效数字格式（包含多个小数点）");
                    }
                    sb.Append(expr[i]);
                    i++;
                }
                var text = sb.ToString();
                if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var num))
                    throw new FormulaException($"无法解析数字 '{text}'");
                tokens.Add(new Token(TokenType.Number, text, num));
                continue;
            }

            if (char.IsLetter(ch) || ch == '_')
            {
                var start = i;
                while (i < expr.Length && (char.IsLetterOrDigit(expr[i]) || expr[i] == '_'))
                    i++;
                var ident = expr[start..i];
                tokens.Add(new Token(TokenType.Identifier, ident));
                continue;
            }

            tokens.Add(ch switch
            {
                '+' => new Token(TokenType.Plus, "+"),
                '-' => new Token(TokenType.Minus, "-"),
                '*' => new Token(TokenType.Star, "*"),
                '/' => new Token(TokenType.Slash, "/"),
                '(' => new Token(TokenType.LParen, "("),
                ')' => new Token(TokenType.RParen, ")"),
                _ => throw new FormulaException($"不支持的字符 '{ch}'")
            });
            i++;
        }

        return tokens;
    }

    private sealed class Parser(IReadOnlyList<Token> tokens, IReadOnlyDictionary<string, decimal> variables)
    {
        private int _pos;

        public bool IsAtEnd => _pos >= tokens.Count;
        public Token Peek() => tokens[_pos];

        public decimal ParseExpression()
        {
            var left = ParseTerm();
            while (!IsAtEnd && (Peek().Type == TokenType.Plus || Peek().Type == TokenType.Minus))
            {
                var op = tokens[_pos++].Type;
                var right = ParseTerm();
                left = op == TokenType.Plus ? left + right : left - right;
            }
            return left;
        }

        private decimal ParseTerm()
        {
            var left = ParseFactor();
            while (!IsAtEnd && (Peek().Type == TokenType.Star || Peek().Type == TokenType.Slash))
            {
                var op = tokens[_pos++].Type;
                var right = ParseFactor();
                if (op == TokenType.Star)
                {
                    left *= right;
                }
                else
                {
                    if (right == 0m)
                        throw new FormulaException("公式出现除以零");
                    left /= right;
                }
            }
            return left;
        }

        private decimal ParseFactor()
        {
            if (IsAtEnd)
                throw new FormulaException("公式不完整，缺少操作数");

            var token = Peek();
            if (token.Type == TokenType.Plus)
            {
                _pos++;
                return ParseFactor();
            }
            if (token.Type == TokenType.Minus)
            {
                _pos++;
                return -ParseFactor();
            }
            if (token.Type == TokenType.LParen)
            {
                _pos++;
                var inner = ParseExpression();
                if (IsAtEnd || Peek().Type != TokenType.RParen)
                    throw new FormulaException("公式缺少右括号 ')'");
                _pos++;
                return inner;
            }
            if (token.Type == TokenType.Number)
            {
                _pos++;
                return token.NumberValue;
            }
            if (token.Type == TokenType.Identifier)
            {
                _pos++;
                foreach (var kv in variables)
                {
                    if (string.Equals(kv.Key, token.Text, StringComparison.OrdinalIgnoreCase))
                        return kv.Value;
                }
                throw new FormulaException($"未知变量 '{token.Text}'");
            }

            throw new FormulaException($"意外的符号 '{token.Text}'");
        }
    }
}
