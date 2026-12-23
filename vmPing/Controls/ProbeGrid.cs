using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using vmPing.Probes;

namespace vmPing.Controls
{
    // A pixel-snapped grid panel that lays out probe cards in uniform columns and rows while
    // giving category headers (# Section Name) a full-width slim band above their cards.
    public class ProbeGrid : Panel
    {
        public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
            nameof(Columns),
            typeof(int),
            typeof(ProbeGrid),
            new FrameworkPropertyMetadata(
                1,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

        public int Columns
        {
            get => (int)GetValue(ColumnsProperty);
            set => SetValue(ColumnsProperty, value);
        }

        public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
            nameof(Rows),
            typeof(int),
            typeof(ProbeGrid),
            new FrameworkPropertyMetadata(
                0,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

        public int Rows
        {
            get => (int)GetValue(RowsProperty);
            set => SetValue(RowsProperty, value);
        }

        public static readonly DependencyProperty SectionGapProperty = DependencyProperty.Register(
            nameof(SectionGap),
            typeof(double),
            typeof(ProbeGrid),
            new FrameworkPropertyMetadata(
                0.0,
                FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));

        public double SectionGap
        {
            get => (double)GetValue(SectionGapProperty);
            set => SetValue(SectionGapProperty, value);
        }

        private sealed class LayoutBand
        {
            public bool IsHeader;
            public UIElement Header;
            public List<UIElement> Cards;
        }

        private static bool IsCategoryHeader(UIElement child)
        {
            return child is FrameworkElement fe
                && fe.DataContext is Probe probe
                && probe.IsComment
                && !probe.IsEditingHostLine;
        }

        public static bool IsCategoryProbe(Probe probe)
        {
            return probe != null && probe.IsComment && !probe.IsEditingHostLine;
        }

        public static void AnalyzeLayout(
            IEnumerable<Probe> probes,
            int columns,
            out int cardRows,
            out int headerCount,
            out int maxSectionCards)
        {
            int safeCols = Math.Max(1, columns);
            cardRows = 0;
            headerCount = 0;
            maxSectionCards = 0;

            int currentSectionCards = 0;
            foreach (Probe probe in probes)
            {
                if (IsCategoryProbe(probe))
                {
                    if (currentSectionCards > 0)
                    {
                        cardRows += (currentSectionCards + safeCols - 1) / safeCols;
                        if (currentSectionCards > maxSectionCards)
                        {
                            maxSectionCards = currentSectionCards;
                        }
                        currentSectionCards = 0;
                    }
                    headerCount++;
                }
                else
                {
                    currentSectionCards++;
                }
            }

            if (currentSectionCards > 0)
            {
                cardRows += (currentSectionCards + safeCols - 1) / safeCols;
                if (currentSectionCards > maxSectionCards)
                {
                    maxSectionCards = currentSectionCards;
                }
            }
        }

        private List<LayoutBand> BuildBands(out int totalCardCount)
        {
            List<LayoutBand> bands = new List<LayoutBand>();
            LayoutBand currentCardsBand = null;
            totalCardCount = 0;

            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed)
                {
                    continue;
                }

                if (IsCategoryHeader(child))
                {
                    currentCardsBand = null;
                    bands.Add(new LayoutBand
                    {
                        IsHeader = true,
                        Header = child
                    });
                }
                else
                {
                    if (currentCardsBand == null)
                    {
                        currentCardsBand = new LayoutBand
                        {
                            IsHeader = false,
                            Cards = new List<UIElement>()
                        };
                        bands.Add(currentCardsBand);
                    }
                    currentCardsBand.Cards.Add(child);
                    totalCardCount++;
                }
            }

            return bands;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            List<LayoutBand> bands = BuildBands(out int totalCardCount);
            int columns = Columns > 0
                ? Columns
                : Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Max(1, totalCardCount))));

            double availWidth = double.IsInfinity(availableSize.Width) ? 800.0 : availableSize.Width;
            double sectionGap = Math.Max(0.0, SectionGap);
            double totalHeaderHeight = 0.0;
            int totalCardRows = 0;

            for (int b = 0; b < bands.Count; b++)
            {
                LayoutBand band = bands[b];
                if (band.IsHeader)
                {
                    if (b > 0)
                    {
                        totalHeaderHeight += sectionGap;
                    }
                    band.Header.Measure(new Size(availWidth, double.PositiveInfinity));
                    totalHeaderHeight += band.Header.DesiredSize.Height;
                }
                else
                {
                    totalCardRows += (band.Cards.Count + columns - 1) / columns;
                }
            }

            int effectiveCardRows = Rows > 0
                ? Math.Max(Rows, totalCardRows)
                : Math.Max(1, totalCardRows);

            double cellWidth = availWidth / columns;
            double cellHeight = double.IsInfinity(availableSize.Height)
                ? 140.0
                : Math.Max(0.0, availableSize.Height - totalHeaderHeight) / effectiveCardRows;

            Size cardConstraint = new Size(Math.Max(0.0, cellWidth), Math.Max(0.0, cellHeight));
            foreach (LayoutBand band in bands)
            {
                if (!band.IsHeader)
                {
                    foreach (UIElement card in band.Cards)
                    {
                        card.Measure(cardConstraint);
                    }
                }
            }

            double finalWidth = double.IsInfinity(availableSize.Width) ? availWidth : availableSize.Width;
            double finalHeight = double.IsInfinity(availableSize.Height)
                ? totalHeaderHeight + (effectiveCardRows * cellHeight)
                : availableSize.Height;

            return new Size(finalWidth, finalHeight);
        }

        protected override Size ArrangeOverride(Size arrangeSize)
        {
            foreach (UIElement child in InternalChildren)
            {
                if (child.Visibility == Visibility.Collapsed)
                {
                    child.Arrange(new Rect());
                }
            }

            List<LayoutBand> bands = BuildBands(out int totalCardCount);
            if (bands.Count == 0)
            {
                return arrangeSize;
            }

            int columns = Columns > 0
                ? Columns
                : Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Max(1, totalCardCount))));

            // Work in whole screen pixels so borders stay sharp at any DPI scaling.
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double widthPx = arrangeSize.Width * dpi.DpiScaleX;
            double heightPx = arrangeSize.Height * dpi.DpiScaleY;

            double sectionGapPx = Math.Round(Math.Max(0.0, SectionGap) * dpi.DpiScaleY);
            double totalHeaderHeightPx = 0.0;
            int totalCardRows = 0;
            for (int b = 0; b < bands.Count; b++)
            {
                LayoutBand band = bands[b];
                if (band.IsHeader)
                {
                    if (b > 0)
                    {
                        totalHeaderHeightPx += sectionGapPx;
                    }
                    totalHeaderHeightPx += Math.Round(band.Header.DesiredSize.Height * dpi.DpiScaleY);
                }
                else
                {
                    totalCardRows += (band.Cards.Count + columns - 1) / columns;
                }
            }

            int effectiveCardRows = Rows > 0
                ? Math.Max(Rows, totalCardRows)
                : Math.Max(1, totalCardRows);

            double cardsAreaHeightPx = Math.Max(0.0, heightPx - totalHeaderHeightPx);
            double headersSoFarPx = 0.0;
            int cardRowOffset = 0;

            for (int b = 0; b < bands.Count; b++)
            {
                LayoutBand band = bands[b];
                if (band.IsHeader)
                {
                    if (b > 0)
                    {
                        headersSoFarPx += sectionGapPx;
                    }
                    double headerHeightPx = Math.Round(band.Header.DesiredSize.Height * dpi.DpiScaleY);
                    double topPx = Math.Round(headersSoFarPx + (cardRowOffset * cardsAreaHeightPx / effectiveCardRows));
                    band.Header.Arrange(new Rect(
                        0.0,
                        topPx / dpi.DpiScaleY,
                        arrangeSize.Width,
                        headerHeightPx / dpi.DpiScaleY));
                    headersSoFarPx += headerHeightPx;
                }
                else
                {
                    for (int i = 0; i < band.Cards.Count; i++)
                    {
                        int col = i % columns;
                        int globalRow = cardRowOffset + (i / columns);

                        double leftPx = Math.Round(col * widthPx / columns);
                        double rightPx = Math.Round((col + 1) * widthPx / columns);
                        double topPx = Math.Round(headersSoFarPx + (globalRow * cardsAreaHeightPx / effectiveCardRows));
                        double bottomPx = Math.Round(headersSoFarPx + ((globalRow + 1) * cardsAreaHeightPx / effectiveCardRows));

                        band.Cards[i].Arrange(new Rect(
                            leftPx / dpi.DpiScaleX,
                            topPx / dpi.DpiScaleY,
                            Math.Max(0.0, rightPx - leftPx) / dpi.DpiScaleX,
                            Math.Max(0.0, bottomPx - topPx) / dpi.DpiScaleY));
                    }

                    cardRowOffset += (band.Cards.Count + columns - 1) / columns;
                }
            }

            return arrangeSize;
        }
    }
}
