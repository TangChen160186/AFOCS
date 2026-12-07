using System;
using System.Globalization;
using System.Windows.Data;
using AFOCS.Framework.Framework.Services;

namespace AFOCS.App.Converter;

public class UserRoleDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is UserRole role ? Display(role) : value?.ToString() ?? string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value;

    public static string Display(UserRole role) => role switch
    {
        UserRole.Administrator => "管理员",
        UserRole.Engineer => "工程",
        UserRole.Operator => "操作员",
        _ => role.ToString(),
    };
}
