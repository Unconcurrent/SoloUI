using System.Linq.Expressions;
using SoloDatabase;
using DocumentValue = SoloDatabase.JsonSerializator.JsonValue;

namespace SoloDB.Browser;

internal sealed partial class BrowserSession
{
    // The operation numbers are SoloDB 1.4.3's NATIVE_VALUE conversions. Each entry
    // couples the expression used in ORDER BY to the CLR selector sent to SoloDB.
    private abstract class FieldIndex
    {
        private static readonly FieldIndex _json = new Typed<DocumentValue>();
        private static readonly FieldIndex _double = new Typed<double>(17);
        private static readonly FieldIndex _int64 = new Typed<long>(19);
        private static readonly FieldIndex _int32 = new Typed<int>(20);
        private static readonly Dictionary<string, FieldIndex> _types = new(StringComparer.Ordinal)
        {
            ["Double"] = _double,
            ["TimeOnly"] = _double,
            ["TimeSpan"] = _double,
            ["Single"] = new Typed<float>(18),
            ["IntPtr"] = _int64,
            ["UIntPtr"] = new Typed<ulong>(23),
            ["Char"] = new Character(),
            ["Int64"] = _int64,
            ["DateTime"] = _int64,
            ["DateTimeOffset"] = _int64,
            ["Int32"] = _int32,
            ["DateOnly"] = _int32,
            ["Int16"] = new Typed<short>(21),
            ["SByte"] = new Typed<sbyte>(22),
            ["UInt64"] = new Typed<ulong>(23),
            ["UInt32"] = new Typed<uint>(24),
            ["UInt16"] = new Typed<ushort>(25),
            ["Byte"] = new Typed<byte>(26),
        };

        internal static FieldIndex Resolve(Model model, params string[] path)
        {
            foreach (var field in path) model = model.Value.Field(field);
            return _types.GetValueOrDefault(model.Value.Name, _json);
        }

        internal abstract string ExpressionSql(string field);
        internal abstract int Apply(ISoloDBCollection<DocumentValue> collection, string[] path, IndexAction action);

        // SoloDB's Dyn<char> describes an untyped JSON scalar. Typed Char members use
        // the native UTF-16 projection instead, including its generated index identity.
        private sealed class Character : FieldIndex
        {
            internal override string ExpressionSql(string field) => CharacterSql(PathOf(field));

            private static string CharacterSql(string path) =>
                $"CHARACTER_VALUE(7, jsonb_extract(\"Value\", '{path.Replace("'", "''", StringComparison.Ordinal)}'), NULL, NULL)";

            internal override int Apply(ISoloDBCollection<DocumentValue> collection, string[] path, IndexAction action)
            {
                string expression = CharacterSql("$" + string.Concat(path.Select(part => PathOf(part)[1..])));
                string key = new(expression.Where(c => char.IsAsciiLetterOrDigit(c) || c == '_').ToArray());
                var name = QuoteSqlIdentifier($"{collection.Name}_index_{key}");
                using var db = collection.GetInternalConnection();
                using var command = db.CreateCommand();
                string unique = action == IndexAction.Unique ? "UNIQUE " : "";
                command.CommandText = action == IndexAction.Drop ? $"DROP INDEX IF EXISTS {name}" :
                    $"CREATE {unique}INDEX IF NOT EXISTS {name} ON {QuoteSqlIdentifier(collection.Name)}({expression})";
                return command.ExecuteNonQuery();
            }
        }

        private sealed class Typed<T>(int? operation = null) : FieldIndex
        {
            private static readonly Expression<Func<DocumentValue, T>> _selector = row => row.Dyn<T>("");

            internal override string ExpressionSql(string field)
            {
                var path = PathOf(field).Replace("'", "''", StringComparison.Ordinal);
                string source = operation == 23 ? $"(Value -> '{path}')" : $"jsonb_extract(Value,'{path}')";
                return operation == null ? source : $"DECIMAL(51, {operation}, {source})";
            }

            internal override int Apply(ISoloDBCollection<DocumentValue> collection, string[] path, IndexAction action)
            {
                if (path.Length == 0) throw new ArgumentException("Select a stored field.", nameof(path));
                var lookup = (MethodCallExpression)_selector.Body;
                Expression target = _selector.Parameters[0];
                for (int i = 0; i < path.Length - 1; i++)
                    target = Expression.Call(((MethodCallExpression)Typed<DocumentValue>._selector.Body).Method,
                        target, Expression.Constant(path[i]));
                var body = Expression.Call(lookup.Method, target, Expression.Constant(path[^1]));
                var selector = _selector.Update(body, _selector.Parameters);
                return action switch
                {
                    IndexAction.Create => collection.EnsureIndex(selector),
                    IndexAction.Unique => collection.EnsureUniqueAndIndex(selector),
                    IndexAction.Drop => collection.DropIndexIfExists(selector),
                    _ => throw new ArgumentOutOfRangeException(nameof(action))
                };
            }
        }
    }
}
