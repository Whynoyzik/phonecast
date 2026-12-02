// Минимальная JSON-сериализация/десериализация на System.Text.Json.
// Заменяет JavaScriptSerializer из System.Web.Extensions для .NET 8.
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PhoneCast
{
    static class Json
    {
        public static string Serialize(object value)
        {
            return JsonSerializer.Serialize(value);
        }

        public static T Deserialize<T>(string json)
        {
            // System.Text.Json отдаёт в object не строку/число, а JsonElement, с которым старый код
            // (Convert.ToString, перебор вложенных списков) не работает. Поэтому словарь собираем сами.
            // Остальные типы (в том числе List<Dictionary<…>>) разбирает обычный JsonSerializer.
            if (typeof(T) == typeof(Dictionary<string, object>))
            {
                using (JsonDocument doc = JsonDocument.Parse(json))
                    return (T)ToObject(doc.RootElement);
            }
            return JsonSerializer.Deserialize<T>(json);
        }

        static object ToObject(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    Dictionary<string, object> d = new Dictionary<string, object>();
                    foreach (JsonProperty p in e.EnumerateObject())
                        d[p.Name] = ToObject(p.Value);
                    return d;
                case JsonValueKind.Array:
                    List<object> list = new List<object>();
                    foreach (JsonElement item in e.EnumerateArray()) list.Add(ToObject(item));
                    return list;
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number:
                    if (e.TryGetInt32(out int i)) return i;
                    if (e.TryGetInt64(out long l)) return l;
                    return e.GetDouble();
                case JsonValueKind.Null:
                default: return null;
            }
        }
    }
}
