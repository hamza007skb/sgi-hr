using System.Globalization;

namespace Hrms.Core.Payroll;

public sealed class FormulaException(string message) : Exception(message);

/// <summary>
/// A small, safe expression language for pay components, e.g. <c>ROUND(BASIC * 0.0833, 0)</c> or
/// <c>IF(GRADE_LEVEL &lt;= 3, OT_HOURS * GROSS / 240 * 1.5, 0)</c>. Decimal arithmetic throughout,
/// so money never picks up binary floating-point error. No access to anything but the variables
/// it is given: formulas are typed by customers' payroll staff and must not be able to do harm.
///
/// Grammar: + - * / ( ), comparisons (= &lt;&gt; &lt; &lt;= &gt; &gt;=, giving 1 or 0), AND, OR, NOT,
/// and functions MIN, MAX, ROUND(x[, digits]), FLOOR, CEILING, ABS, IF(condition, then, else).
/// Identifiers are case-insensitive.
/// </summary>
public sealed class Formula
{
    private readonly Node _root;
    public string Text { get; }
    /// <summary>Every identifier the formula reads, upper-cased. Used for dependency ordering and validation.</summary>
    public IReadOnlySet<string> Variables { get; }

    private Formula(string text, Node root, HashSet<string> variables) => (Text, _root, Variables) = (text, root, variables);

    public static Formula Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new FormulaException("The formula is empty.");
        var parser = new Parser(Tokenize(text));
        var root = parser.ParseExpression();
        if (!parser.AtEnd) throw new FormulaException($"Unexpected '{parser.Peek.Text}' at position {parser.Peek.Position + 1}.");
        var vars = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        root.CollectVariables(vars);
        return new Formula(text, root, vars);
    }

    public static bool TryParse(string text, out Formula? formula, out string? error)
    {
        try { formula = Parse(text); error = null; return true; }
        catch (FormulaException ex) { formula = null; error = ex.Message; return false; }
    }

    public decimal Evaluate(IReadOnlyDictionary<string, decimal> variables) => _root.Evaluate(variables);

    // ---- tokenizer --------------------------------------------------------------------------

    private enum T { Number, Ident, Op, LParen, RParen, Comma, End }
    private sealed record Token(T Kind, string Text, int Position);

    private static List<Token> Tokenize(string s)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            var start = i;
            if (char.IsDigit(c) || (c == '.' && i + 1 < s.Length && char.IsDigit(s[i + 1])))
            {
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
                tokens.Add(new Token(T.Number, s[start..i], start));
            }
            else if (char.IsLetter(c) || c == '_')
            {
                while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
                tokens.Add(new Token(T.Ident, s[start..i].ToUpperInvariant(), start));
            }
            else if (c == '(') { tokens.Add(new Token(T.LParen, "(", i++)); }
            else if (c == ')') { tokens.Add(new Token(T.RParen, ")", i++)); }
            else if (c == ',') { tokens.Add(new Token(T.Comma, ",", i++)); }
            else if (i + 1 < s.Length && s.Substring(i, 2) is "<=" or ">=" or "<>" or "!=")
            {
                tokens.Add(new Token(T.Op, s.Substring(i, 2) == "!=" ? "<>" : s.Substring(i, 2), i));
                i += 2;
            }
            else if ("+-*/<>=".Contains(c)) { tokens.Add(new Token(T.Op, c.ToString(), i++)); }
            else throw new FormulaException($"Unexpected character '{c}' at position {i + 1}.");
        }
        tokens.Add(new Token(T.End, "end of formula", s.Length));
        return tokens;
    }

    // ---- parser (recursive descent, lowest precedence first) ---------------------------------

    private sealed class Parser(List<Token> tokens)
    {
        private int _pos;
        public Token Peek => tokens[_pos];
        public bool AtEnd => Peek.Kind == T.End;
        private Token Next() => tokens[_pos++];
        private bool IsIdent(string word) => Peek.Kind == T.Ident && Peek.Text == word;
        private bool IsOp(params string[] ops) => Peek.Kind == T.Op && ops.Contains(Peek.Text);

        public Node ParseExpression() => ParseOr();

        private Node ParseOr()
        {
            var left = ParseAnd();
            while (IsIdent("OR")) { Next(); left = new Binary("OR", left, ParseAnd()); }
            return left;
        }

        private Node ParseAnd()
        {
            var left = ParseNot();
            while (IsIdent("AND")) { Next(); left = new Binary("AND", left, ParseNot()); }
            return left;
        }

        private Node ParseNot()
        {
            if (IsIdent("NOT")) { Next(); return new Not(ParseNot()); }
            return ParseComparison();
        }

        private Node ParseComparison()
        {
            var left = ParseAdditive();
            while (IsOp("=", "<>", "<", "<=", ">", ">=")) { var op = Next().Text; left = new Binary(op, left, ParseAdditive()); }
            return left;
        }

        private Node ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (IsOp("+", "-")) { var op = Next().Text; left = new Binary(op, left, ParseMultiplicative()); }
            return left;
        }

        private Node ParseMultiplicative()
        {
            var left = ParseUnary();
            while (IsOp("*", "/")) { var op = Next().Text; left = new Binary(op, left, ParseUnary()); }
            return left;
        }

        private Node ParseUnary()
        {
            if (IsOp("-")) { Next(); return new Negate(ParseUnary()); }
            if (IsOp("+")) { Next(); return ParseUnary(); }
            return ParsePrimary();
        }

        private Node ParsePrimary()
        {
            var t = Next();
            switch (t.Kind)
            {
                case T.Number:
                    if (!decimal.TryParse(t.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
                        throw new FormulaException($"'{t.Text}' is not a valid number.");
                    return new Number(n);
                case T.LParen:
                    var inner = ParseExpression();
                    Expect(T.RParen, ")");
                    return inner;
                case T.Ident when Peek.Kind == T.LParen:
                    Next();
                    var args = new List<Node>();
                    if (Peek.Kind != T.RParen)
                        do args.Add(ParseExpression()); while (Peek.Kind == T.Comma && Next() is not null);
                    Expect(T.RParen, ")");
                    return Function.Create(t.Text, args);
                case T.Ident:
                    if (t.Text is "AND" or "OR" or "NOT") throw new FormulaException($"'{t.Text}' needs a value on each side.");
                    return new Variable(t.Text);
                default:
                    throw new FormulaException(t.Kind == T.End ? "The formula ends too early." : $"Unexpected '{t.Text}' at position {t.Position + 1}.");
            }
        }

        private void Expect(T kind, string text)
        {
            if (Peek.Kind != kind) throw new FormulaException($"Expected '{text}' at position {Peek.Position + 1}, found {(Peek.Kind == T.End ? "the end" : $"'{Peek.Text}'")}.");
            Next();
        }
    }

    // ---- syntax tree ------------------------------------------------------------------------

    private abstract class Node
    {
        public abstract decimal Evaluate(IReadOnlyDictionary<string, decimal> v);
        public virtual void CollectVariables(HashSet<string> into) { }
    }

    private sealed class Number(decimal value) : Node
    {
        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v) => value;
    }

    private sealed class Variable(string name) : Node
    {
        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v) =>
            v.TryGetValue(name, out var value) ? value : throw new FormulaException($"Unknown name '{name}'.");
        public override void CollectVariables(HashSet<string> into) => into.Add(name);
    }

    private sealed class Negate(Node operand) : Node
    {
        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v) => -operand.Evaluate(v);
        public override void CollectVariables(HashSet<string> into) => operand.CollectVariables(into);
    }

    private sealed class Not(Node operand) : Node
    {
        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v) => operand.Evaluate(v) == 0 ? 1 : 0;
        public override void CollectVariables(HashSet<string> into) => operand.CollectVariables(into);
    }

    private sealed class Binary(string op, Node left, Node right) : Node
    {
        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v)
        {
            // AND/OR short-circuit so IF-style guards work, e.g. DAYS > 0 AND X / DAYS > 1.
            if (op == "AND") return left.Evaluate(v) != 0 && right.Evaluate(v) != 0 ? 1 : 0;
            if (op == "OR") return left.Evaluate(v) != 0 || right.Evaluate(v) != 0 ? 1 : 0;
            var a = left.Evaluate(v);
            var b = right.Evaluate(v);
            return op switch
            {
                "+" => a + b,
                "-" => a - b,
                "*" => a * b,
                "/" => b == 0 ? throw new FormulaException("Division by zero.") : a / b,
                "=" => a == b ? 1 : 0,
                "<>" => a != b ? 1 : 0,
                "<" => a < b ? 1 : 0,
                "<=" => a <= b ? 1 : 0,
                ">" => a > b ? 1 : 0,
                ">=" => a >= b ? 1 : 0,
                _ => throw new FormulaException($"Unknown operator '{op}'.")
            };
        }

        public override void CollectVariables(HashSet<string> into)
        {
            left.CollectVariables(into);
            right.CollectVariables(into);
        }
    }

    private sealed class Function : Node
    {
        private readonly string _name;
        private readonly List<Node> _args;
        private Function(string name, List<Node> args) => (_name, _args) = (name, args);

        public static readonly string[] Names = ["MIN", "MAX", "ROUND", "FLOOR", "CEILING", "ABS", "IF"];

        public static Function Create(string name, List<Node> args)
        {
            var (min, max) = name switch
            {
                "MIN" or "MAX" => (1, int.MaxValue),
                "ROUND" => (1, 2),
                "FLOOR" or "CEILING" or "ABS" => (1, 1),
                "IF" => (3, 3),
                _ => throw new FormulaException($"Unknown function '{name}'. Available: {string.Join(", ", Names)}.")
            };
            if (args.Count < min || args.Count > max)
                throw new FormulaException($"{name} takes {(min == max ? min.ToString() : max == int.MaxValue ? $"at least {min}" : $"{min} or {max}")} argument(s), not {args.Count}.");
            return new Function(name, args);
        }

        public override decimal Evaluate(IReadOnlyDictionary<string, decimal> v) => _name switch
        {
            "MIN" => _args.Min(a => a.Evaluate(v)),
            "MAX" => _args.Max(a => a.Evaluate(v)),
            "ROUND" => Math.Round(_args[0].Evaluate(v), _args.Count > 1 ? (int)Math.Clamp(_args[1].Evaluate(v), 0, 10) : 0, MidpointRounding.AwayFromZero),
            "FLOOR" => Math.Floor(_args[0].Evaluate(v)),
            "CEILING" => Math.Ceiling(_args[0].Evaluate(v)),
            "ABS" => Math.Abs(_args[0].Evaluate(v)),
            // Only the chosen branch is evaluated, so IF(DAYS = 0, 0, X / DAYS) is safe.
            "IF" => _args[0].Evaluate(v) != 0 ? _args[1].Evaluate(v) : _args[2].Evaluate(v),
            _ => throw new FormulaException($"Unknown function '{_name}'.")
        };

        public override void CollectVariables(HashSet<string> into) { foreach (var a in _args) a.CollectVariables(into); }
    }
}
