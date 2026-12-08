using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Viewers
{
internal sealed class BoolToVisibility : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = default(bool);
        int offset;
        if (value is bool)
        {
            flag = (bool)value;
            offset = 1;
        }
        else
        {
            offset = 0;
        }
        return (((uint)offset & (flag ? 1 : 0)) == 0) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility visibility && visibility == Visibility.Visible;
    }
}
internal sealed class AvatarToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        try
        {
            if (!(value is ImageSource image))
            {
                return new SolidColorBrush(Color.FromArgb(48, 136, 136, 136));
            }
            return new ImageBrush(image)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };
        }
        catch
        {
            return new SolidColorBrush(Color.FromArgb(48, 136, 136, 136));
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
    }
}
