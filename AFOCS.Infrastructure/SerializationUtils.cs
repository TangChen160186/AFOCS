using MessagePack;
using MessagePack.Resolvers;

namespace AFOCS.Infrastructure;

public static class SerializationUtils
{
    // 默认的序列化配置
    private static readonly MessagePackSerializerOptions DefaultOptions;

    static SerializationUtils()
    {
        // 初始化标准配置（支持动态类型、忽略未标记的成员）
        DefaultOptions = MessagePackSerializerOptions.Standard
            .WithResolver(ContractlessStandardResolver.Instance);
    }


    public static byte[] Serialize<T>(T obj, bool useCompression = false)
    {
        if (obj == null)
            throw new ArgumentNullException(nameof(obj));

        return MessagePackSerializer.Serialize(obj, DefaultOptions);
    }
    public static T Deserialize<T>(byte[] bytes, bool useCompression = false)
    {
        if (bytes == null || bytes.Length == 0)
            throw new ArgumentNullException(nameof(bytes));

        return MessagePackSerializer.Deserialize<T>(bytes, DefaultOptions);
    }
}