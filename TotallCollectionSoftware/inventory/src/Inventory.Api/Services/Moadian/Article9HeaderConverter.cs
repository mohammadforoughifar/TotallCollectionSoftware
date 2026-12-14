using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Inventory.Api.Services.Moadian;

/// <summary>
/// Converter‌ای که فیلد «قاعدهٔ ارسال صورتحساب» (<c>insr = 1</c>) را — فقط برای
/// صورتحساب‌های موضوع ماده ۹ — به JSON سریال‌شدهٔ <c>InvoiceHeaderDto</c> اضافه می‌کند.
///
/// این کلاس با <c>JsonConverterFactory</c> ساخته شده تا تایپ موردنظر را در زمان
/// اجرا پیدا کند؛ پس به نام دقیق کلاس در SDK گره نمی‌خورد و پس از ارتقای SDK هم
/// تا وقتی نام <c>InvoiceHeaderDto</c> برجاست کار می‌کند.
///
/// فقط همان ورودی صورتحساب را تحت تأثیر قرار می‌دهد که
/// <see cref="MoadianArticle9.Mark"/> علامت خورده باشد.
/// </summary>
public sealed class Article9HeaderConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.Name == MoadianArticle9.HeaderTypeName;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(
            typeof(Article9HeaderConverter<>).MakeGenericType(typeToConvert))!;
}

/// <summary>پیاده‌سازی واقعی تزریق — روی هر نوع header کار می‌کند.</summary>
public sealed class Article9HeaderConverter<T> : JsonConverter<T>
{
    private static readonly PropertyInfo? TaxIdProp =
        typeof(T).GetProperty(MoadianArticle9.TaxIdProperty);

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        // ما فقط می‌نویسیم؛ خواندن را به serializer پیش‌فرض واگذار می‌کنیم.
        (T)JsonSerializer.Deserialize(ref reader, typeToConvert, CloneWithoutThis(options))!;

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        var taxId = TaxIdProp?.GetValue(value) as string;

        // صورتحساب موضوع ماده ۹ نیست ⇒ خروجی کاملاً پیش‌فرض (هیچ فیلد اضافه‌ای)
        if (!MoadianArticle9.ShouldInject(taxId))
        {
            WriteDefault(writer, value, options);
            return;
        }

        writer.WriteStartObject();
        using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, CloneWithoutThis(options))))
        {
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                // اگر SDK در نسخه‌ای insr را رسماً آورد، مقدار خودش را دست نزن
                if (string.Equals(prop.Name, "insr", StringComparison.Ordinal))
                    continue;
                prop.WriteTo(writer);
            }
        }

        // «قاعدهٔ ارسال صورتحساب» — تنها فیلد تزریقی
        writer.WriteNumber("insr", 1);
        writer.WriteEndObject();
    }

    private static void WriteDefault(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, CloneWithoutThis(options)));
        doc.RootElement.WriteTo(writer);
    }

    /// <summary>
    /// یک نسخهٔ از options که این converter در آن نیست — وگرنه
    /// <c>JsonSerializer.Serialize</c> داخل <see cref="Write"/> بازگشت بی‌نهایت می‌کند.
    /// </summary>
    private static JsonSerializerOptions CloneWithoutThis(JsonSerializerOptions options)
    {
        var clone = new JsonSerializerOptions(options);
        for (int i = clone.Converters.Count - 1; i >= 0; i--)
            if (clone.Converters[i] is Article9HeaderConverterFactory
                || (clone.Converters[i].GetType().IsGenericType
                    && clone.Converters[i].GetType().GetGenericTypeDefinition() == typeof(Article9HeaderConverter<>)))
                clone.Converters.RemoveAt(i);
        return clone;
    }
}
