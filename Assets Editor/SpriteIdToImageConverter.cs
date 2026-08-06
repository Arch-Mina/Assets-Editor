using System;
using System.Globalization;
using System.Windows.Data;

namespace Assets_Editor
{
    // DigiEditor: converte um sprite id -> BitmapImage sob demanda. Usado pelos
    // tiles das listas em grade (VirtualizingWrapPanel) - so os tiles realizados
    // (visiveis) pela virtualizacao chamam isto, entao nao carrega os ~288k de uma vez.
    public class SpriteIdToImageConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            try
            {
                return Utils.SafeSprite(System.Convert.ToInt32(value));
            }
            catch
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
