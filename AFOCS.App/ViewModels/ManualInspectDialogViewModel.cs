using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using AFOCS.VisionEditor.Models;
using Caliburn.Micro;
using HalconDotNet;

namespace AFOCS.App.ViewModels;

/// <summary>
/// 视觉检测手动干预弹窗：左侧列出检测失败项，点击可编辑项在右侧拖动测量线。
/// 交互方式与视觉模板编辑器一致（HDrawingObject LINE）。
/// 完成 / 取消 / 右上角关闭。
/// </summary>
[Export]
[PartCreationPolicy(CreationPolicy.NonShared)]
public class ManualInspectDialogViewModel : PropertyChangedBase
{
    private HSmartWindowControlWPF? _halconControl;
    private HWindow? _halconWindow;
    private HImage? _hImage;
    private HDrawingObject? _currentLine;
    private HDrawingObject.HDrawingObjectCallback? _activeCallback; // 防 GC 回收
    private bool _ready;

    /// <summary>当前检测失败的图像</summary>
    public PixelData Image { get; set; } = null!;

    /// <summary>检测失败项列表（找边项可编辑，NCC/找点为仅提示项）</summary>
    public IReadOnlyList<ManualInspectItem> Items { get; set; } = [];

    private ManualInspectItem? _selectedItem;
    public ManualInspectItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (Set(ref _selectedItem, value))
                ShowLineForSelected();
        }
    }

    /// <summary>是否已取消（默认取消；点击完成才置为 false）</summary>
    public bool Cancelled { get; private set; } = true;

    private string _statusText = "准备就绪";
    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    /// <summary>在 HSmart 控件 Loaded 时注入，显示图像并默认选中第一个可编辑项</summary>
    public void SetHalconControl(HSmartWindowControlWPF control)
    {
        _halconControl = control;
        _halconWindow = control.HalconWindow;

        try
        {
            _hImage?.Dispose();
            _hImage = Image.ToHImage();
            _hImage.GetImageSize(out int width, out int height);
            _halconWindow.SetPart(0, 0, height - 1, width - 1);
            _halconWindow.DispObj(_hImage);
            _halconWindow.SetLineWidth(2);
            _halconControl.SetFullImagePart();

            _ready = true;
            SelectedItem = Items.FirstOrDefault(i => i.Editable);
            UpdateStatus();
        }
        catch (Exception ex)
        {
            StatusText = "图像加载失败：" + ex.Message;
        }
    }

    private void ShowLineForSelected()
    {
        if (!_ready || _halconWindow == null || _hImage == null)
            return;

        DetachCurrentLine();
        _halconWindow.DispObj(_hImage); // 重绘底图，清除旧线

        if (SelectedItem == null || !SelectedItem.Editable)
        {
            UpdateStatus();
            return;
        }

        _currentLine = HDrawingObject.CreateDrawingObject(
            HDrawingObject.HDrawingObjectType.LINE,
            new HTuple[] { SelectedItem.Row1, SelectedItem.Col1, SelectedItem.Row2, SelectedItem.Col2 });
        _currentLine.SetDrawingObjectParams(new HTuple("color"), new HTuple("green"));

        _activeCallback = OnLineChanged;
        _currentLine.OnDrag(_activeCallback);
        _currentLine.OnResize(_activeCallback);
        _halconWindow.AttachDrawingObjectToWindow(_currentLine);

        UpdateStatus();
    }

    private void OnLineChanged(IntPtr drawid, IntPtr windowHandle, string type)
    {
        if (_currentLine == null || SelectedItem == null)
            return;

        var param = _currentLine.GetDrawingObjectParams(new HTuple("row1", "column1", "row2", "column2"));
        double[] vals = param.ToDArr();
        param.Dispose();

        SelectedItem.Row1 = vals[0];
        SelectedItem.Col1 = vals[1];
        SelectedItem.Row2 = vals[2];
        SelectedItem.Col2 = vals[3];
    }

    private void DetachCurrentLine()
    {
        if (_currentLine != null && _halconWindow != null)
        {
            _halconWindow.DetachDrawingObjectFromWindow(_currentLine);
            _currentLine.Dispose();
        }
        _currentLine = null;
    }

    private void UpdateStatus()
    {
        if (SelectedItem == null)
            StatusText = "无可编辑项，请关闭窗口";
        else if (SelectedItem.Editable)
            StatusText = $"请拖动绿色线段对准「{SelectedItem.DisplayName}」";
        else
            StatusText = $"「{SelectedItem.DisplayName}」无法手动干预";
    }

    public void Finish() => Cancelled = false;

    public void Cancel() => Cancelled = true;
}

/// <summary>手动干预失败项（找边项可编辑测量线，NCC/找点为仅提示项）</summary>
public class ManualInspectItem
{
    public string Key { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool Editable { get; init; }
    public string FailReason { get; init; } = "";

    // 测量线（Editable 项有效），默认即模板线
    public double Row1 { get; set; }
    public double Col1 { get; set; }
    public double Row2 { get; set; }
    public double Col2 { get; set; }

    public DrawnEdgeLine ToDrawnLine() => new(Row1, Col1, Row2, Col2);
}

/// <summary>一条人工绘制的线段（图像坐标）</summary>
public class DrawnEdgeLine
{
    public double Row1 { get; }
    public double Col1 { get; }
    public double Row2 { get; }
    public double Col2 { get; }

    public DrawnEdgeLine(double row1, double col1, double row2, double col2)
    {
        Row1 = row1;
        Col1 = col1;
        Row2 = row2;
        Col2 = col2;
    }
}
