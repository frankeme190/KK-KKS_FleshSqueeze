#if KK
using UnityEngine.UI;

namespace FleshSqueeze.UI
{
    public static class UnityUiApi
    {
        static readonly Slider.SliderEvent EmptySlider = new Slider.SliderEvent();
        static readonly InputField.OnChangeEvent EmptyInput = new InputField.OnChangeEvent();

        public static void SetValueWithoutNotify(this Slider slider, float value)
        {
            var listeners = slider.onValueChanged;
            try
            {
                slider.onValueChanged = EmptySlider;
                slider.value = value;
            }
            finally
            {
                slider.onValueChanged = listeners;
            }
        }

        public static void SetTextWithoutNotify(this InputField input, string value)
        {
            var listeners = input.onValueChanged;
            try
            {
                input.onValueChanged = EmptyInput;
                input.text = value;
            }
            finally
            {
                input.onValueChanged = listeners;
            }
        }
    }
}
#endif
