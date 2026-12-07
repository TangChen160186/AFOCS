using System.ComponentModel;
using System.Text.Json.Serialization;
using AFOCS.Infrastructure;
using Caliburn.Micro;

namespace AFOCS.App.Models;

/// <summary>
/// 全局变量项：一个命名变量，分别保存左、右工位各自的值，供流程节点跨流程共享。
/// 同一份流程在左/右工位执行时读写各自工位的值，因此节点绑定只需一个 Id。
/// </summary>
public class GlobalVariableItem : PropertyChangedBase
{
    [JsonIgnore]
    [Browsable(false)]
    public override bool IsNotifying { get; set; }

    /// <summary>稳定标识：流程节点按 Id 引用变量（左右工位共用），名称可修改而不影响绑定。</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    private string _name = string.Empty;
    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    private double _leftValue;
    /// <summary>左工位的值</summary>
    public double LeftValue
    {
        get => _leftValue;
        set => Set(ref _leftValue, value);
    }

    private double _rightValue;
    /// <summary>右工位的值</summary>
    public double RightValue
    {
        get => _rightValue;
        set => Set(ref _rightValue, value);
    }

    /// <summary>取指定工位的值（0 / 未指定时回退为左工位）</summary>
    public double GetValue(WorkPos station)
        => station == WorkPos.Right ? RightValue : LeftValue;

    /// <summary>写指定工位的值（0 / 未指定时回退为左工位）</summary>
    public void SetValue(WorkPos station, double value)
    {
        if (station == WorkPos.Right)
            RightValue = value;
        else
            LeftValue = value;
    }
}

/// <summary>
/// 全局变量配置：通过 <see cref="IConfigService"/> 持久化到 Configs/全局变量.json。
/// </summary>
[ConfigPath("全局变量")]
public class GlobalVariableConfig
{
    public List<GlobalVariableItem> Variables { get; set; } = [];
}
