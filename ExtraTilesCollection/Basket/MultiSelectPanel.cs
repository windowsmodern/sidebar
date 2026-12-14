using System;
using System.Windows;
using System.Windows.Controls;
namespace WindowsModern.Basket
{
	/// <summary>
	/// 完美还原 Longhorn 4074 原版多选缩略图层叠（圆弧景深）效果的面板。
	/// </summary>
	public class MultiSelectPanel: Panel
	{
		/// <summary>
		/// 测量逻辑。
		/// </summary>
		protected override Size MeasureOverride (Size availableSize)
		{
			foreach (UIElement child in InternalChildren)
			{
				child.Measure (availableSize);
			}
			return availableSize;
		}
		/// <summary>
		/// 核心排列逻辑，严格还原反编译源码中的数学公式。
		/// </summary>
		protected override Size ArrangeOverride (Size finalSize)
		{
			int count = InternalChildren.Count;
			if (count == 0)
			{
				return finalSize;
			}
			float num = count - 1;
			float num2 = (float)(1.0 - (double)num / 6.0 * 0.3);
			for (int i = 0; i < count; i++)
			{
				UIElement child = InternalChildren [i];
				int nIndex = count - 1 - i;
				float num4 = (float)((double)num2 - (double)nIndex * 0.01);
				double num5 = (count == 1) ? 0.0 : ((double)(float)(count - nIndex - 1) / (double)num);
				float num6 = (float)num5;
				float num7 = (float)Math.Sqrt (0.96);
				float num8 = (float)Math.Sqrt (0.36);
				double num9 = 0.6 * (double)num6 + 0.2;
				double num10 = 1.0 - (double)num2;
				float num11 = (float)(((double)(float)Math.Sqrt (Math.Max (0, 1.0 - num9 * num9)) - (double)num8) / ((double)num7 - (double)num8) * num10);
				double elementScale = (double)num4;
				double actualW = finalSize.Width * elementScale;
				double actualH = finalSize.Height * elementScale;
				double actualX = finalSize.Width * (double)(num6 * num10);
				double bottomOffset = finalSize.Height * (double)num11;
				double actualY = finalSize.Height - actualH - bottomOffset;
				double opacity = 1.0 - (double)nIndex * 0.15;
				child.Opacity = Math.Max (0.1, opacity);
				child.Arrange (new Rect (actualX, actualY, actualW, actualH));
				Panel.SetZIndex (child, count - nIndex);
			}
			return finalSize;
		}
	}
}