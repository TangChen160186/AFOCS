using System.ComponentModel;

namespace AFOCS.Infrastructure;

[Flags]
public enum WorkPos
{
    [Description("左工位")]
    Left = 1,
    [Description("右工位")]
    Right = 2,
}
