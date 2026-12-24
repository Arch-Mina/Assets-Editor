using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Assets_Editor
{
    // dialog manager for export popups
    public class BooleanOrInverterConverter : IMultiValueConverter {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
            // If ANY value is true → return false (disable background)
            foreach (var value in values) {
                if (value is bool b && b)
                    return false;
            }

            // If NONE are true → return true (enable background)
            return true;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) {
            throw new NotImplementedException();
        }
    }

    public class ArithmeticConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || parameter == null)
            {
                return null;
            }

            double doubleValue = System.Convert.ToDouble(value);
            double doubleParameter = System.Convert.ToDouble(parameter);

            // Perform arithmetic operations here based on the parameter
            if (doubleParameter > 0)
            {
                // Addition
                double result = doubleValue + doubleParameter;
                return result;
            }
            else if (doubleParameter < 0)
            {
                // Subtraction
                double result = doubleValue - Math.Abs(doubleParameter);
                return result;
            }
            else
            {
                // Multiplication
                double result = doubleValue * doubleParameter;
                return result;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null || parameter == null)
            {
                return null;
            }

            double doubleValue = System.Convert.ToDouble(value);
            double doubleParameter = System.Convert.ToDouble(parameter);

            // Perform inverse arithmetic operations here based on the parameter
            if (doubleParameter > 0)
            {
                // Subtraction (inverse of addition)
                double result = doubleValue - doubleParameter;
                return result;
            }
            else if (doubleParameter < 0)
            {
                // Addition (inverse of subtraction)
                double result = doubleValue + Math.Abs(doubleParameter);
                return result;
            }
            else
            {
                // Division (inverse of multiplication)
                if (doubleValue == 0)
                {
                    return 0;
                }
                else
                {
                    double result = doubleValue / doubleParameter;
                    return result;
                }
            }
        }
    }
    public class NullableColorToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null)
            {
                return Brushes.Transparent;
            }

            return new SolidColorBrush((Color)value);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BooleanInverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool booleanValue)
            {
                return !booleanValue;
            }

            return DependencyProperty.UnsetValue;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException("BooleanInverter can only be used for one-way binding");
        }
    }
}
