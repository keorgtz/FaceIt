using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Collections.Specialized;

namespace MeridianUI.Controls.Scheduler
{
    public class MeridianScheduler : Control
    {
        static MeridianScheduler()
        {
            DefaultStyleKeyProperty.OverrideMetadata(typeof(MeridianScheduler), new FrameworkPropertyMetadata(typeof(MeridianScheduler)));
        }

        public MeridianScheduler()
        {
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Delete, OnDeleteExecuted));
        }

        private void OnDeleteExecuted(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Parameter is ISchedulerItem item && Items is IList { IsReadOnly: false, IsFixedSize: false } list)
            {
                list.Remove(item);
                RefreshLayout();
                ItemDeleted?.Invoke(this, new SchedulerItemEventArgs(item));
            }
        }

        #region Dependency Properties

        public static readonly DependencyProperty CategoriesProperty =
            DependencyProperty.Register(nameof(Categories), typeof(IEnumerable), typeof(MeridianScheduler), new PropertyMetadata(null, OnCategoriesChanged));

        public IEnumerable Categories
        {
            get => (IEnumerable)GetValue(CategoriesProperty);
            set => SetValue(CategoriesProperty, value);
        }

        private static void OnCategoriesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MeridianScheduler scheduler)
            {
                scheduler.RebuildFlatCategories();
            }
        }

        public static readonly DependencyProperty FlatCategoriesProperty =
            DependencyProperty.Register(nameof(FlatCategories), typeof(IEnumerable), typeof(MeridianScheduler), new PropertyMetadata(null));

        public IEnumerable FlatCategories
        {
            get => (IEnumerable)GetValue(FlatCategoriesProperty);
            private set => SetValue(FlatCategoriesProperty, value);
        }

        public static readonly DependencyProperty ItemsProperty =
            DependencyProperty.Register(nameof(Items), typeof(IEnumerable), typeof(MeridianScheduler), new PropertyMetadata(null, OnItemsChanged));

        public IEnumerable Items
        {
            get => (IEnumerable)GetValue(ItemsProperty);
            set => SetValue(ItemsProperty, value);
        }

        private static void OnItemsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MeridianScheduler scheduler)
            {
                scheduler.OnItemsChanged(e.OldValue as IEnumerable, e.NewValue as IEnumerable);
            }
        }

        private void OnItemsChanged(IEnumerable? oldValue, IEnumerable? newValue)
        {
            if (oldValue is INotifyCollectionChanged oldNotify)
            {
                oldNotify.CollectionChanged -= OnItemsCollectionChanged;
            }

            if (newValue is INotifyCollectionChanged newNotify)
            {
                newNotify.CollectionChanged += OnItemsCollectionChanged;
            }

            RefreshLayout();
        }

        private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            // Defer refresh to avoid blocking UI if rapid adds happen, although RefreshLayout is synchronous.
            // Using InvokeAsync with Low priority might help batch visual updates if many events fire.
            // However, VM uses Task.Delay(1) between adds, so we will get 1 event per frame approx.
            // Direct call or Normal priority is fine.
            Dispatcher.InvokeAsync(RefreshLayout, System.Windows.Threading.DispatcherPriority.Render);
        }

        public static readonly DependencyProperty StartDateProperty =
            DependencyProperty.Register(nameof(StartDate), typeof(DateTime), typeof(MeridianScheduler), new PropertyMetadata(DateTime.Today, OnLayoutPropertyChanged));

        public DateTime StartDate
        {
            get => (DateTime)GetValue(StartDateProperty);
            set => SetValue(StartDateProperty, value);
        }

        public static readonly DependencyProperty ViewTypeProperty =
            DependencyProperty.Register(nameof(ViewType), typeof(SchedulerViewType), typeof(MeridianScheduler), new PropertyMetadata(SchedulerViewType.Fortnight, OnLayoutPropertyChanged));

        public SchedulerViewType ViewType
        {
            get => (SchedulerViewType)GetValue(ViewTypeProperty);
            set => SetValue(ViewTypeProperty, value);
        }

        public static readonly DependencyProperty HeaderHeightProperty =
            DependencyProperty.Register(nameof(HeaderHeight), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(58.0));

        public double HeaderHeight
        {
            get => (double)GetValue(HeaderHeightProperty);
            set => SetValue(HeaderHeightProperty, value);
        }

        public static readonly DependencyProperty RowHeightProperty =
            DependencyProperty.Register(nameof(RowHeight), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(40.0));

        public double RowHeight
        {
            get => (double)GetValue(RowHeightProperty);
            set => SetValue(RowHeightProperty, value);
        }
        
        public static readonly DependencyProperty MinRowHeightProperty =
            DependencyProperty.Register(nameof(MinRowHeight), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(50.0, OnLayoutPropertyChanged));

        public double MinRowHeight
        {
            get => (double)GetValue(MinRowHeightProperty);
            set => SetValue(MinRowHeightProperty, value);
        }

        public static readonly DependencyProperty MaxRowHeightProperty = DependencyProperty.Register(
            nameof(MaxRowHeight), typeof(double), typeof(MeridianScheduler),
            new PropertyMetadata(double.PositiveInfinity, OnLayoutPropertyChanged), value => value is double height && height > 0);

        public double MaxRowHeight
        {
            get => (double)GetValue(MaxRowHeightProperty);
            set => SetValue(MaxRowHeightProperty, value);
        }

        public static readonly DependencyProperty PixelsPerUnitProperty =
             DependencyProperty.Register(nameof(PixelsPerUnit), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(50.0));

        public double PixelsPerUnit
        {
            get => (double)GetValue(PixelsPerUnitProperty);
            private set => SetValue(PixelsPerUnitProperty, value);
        }

        public static readonly DependencyProperty VisibleDaysProperty =
             DependencyProperty.Register(nameof(VisibleDays), typeof(int), typeof(MeridianScheduler), new PropertyMetadata(7));

        public int VisibleDays
        {
            get => (int)GetValue(VisibleDaysProperty);
            private set => SetValue(VisibleDaysProperty, value);
        }

        public static readonly DependencyProperty ContentTotalWidthProperty =
             DependencyProperty.Register(nameof(ContentTotalWidth), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public double ContentTotalWidth
        {
            get => (double)GetValue(ContentTotalWidthProperty);
            private set => SetValue(ContentTotalWidthProperty, value);
        }

        public static readonly DependencyProperty CategoriesHeaderProperty =
            DependencyProperty.Register(nameof(CategoriesHeader), typeof(string), typeof(MeridianScheduler), new PropertyMetadata("Categories"));

        public string CategoriesHeader
        {
            get => (string)GetValue(CategoriesHeaderProperty);
            set => SetValue(CategoriesHeaderProperty, value);
        }

        public static readonly DependencyProperty CRUDFloatingMenuProperty =
            DependencyProperty.Register(nameof(CRUDFloatingMenu), typeof(bool), typeof(MeridianScheduler), new PropertyMetadata(true));

        public bool CRUDFloatingMenu
        {
            get => (bool)GetValue(CRUDFloatingMenuProperty);
            set => SetValue(CRUDFloatingMenuProperty, value);
        }

        public static readonly DependencyProperty MinItemTitleSizeProperty =
            DependencyProperty.Register(nameof(MinItemTitleSize), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public double MinItemTitleSize
        {
            get => (double)GetValue(MinItemTitleSizeProperty);
            set => SetValue(MinItemTitleSizeProperty, value);
        }

        public static readonly DependencyProperty CategoryFontSizeProperty =
            DependencyProperty.Register(nameof(CategoryFontSize), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public double CategoryFontSize
        {
            get => (double)GetValue(CategoryFontSizeProperty);
            set => SetValue(CategoryFontSizeProperty, value);
        }

        public static readonly DependencyProperty ItemRightClickCommandProperty =
            DependencyProperty.Register(nameof(ItemRightClickCommand), typeof(ICommand), typeof(MeridianScheduler), new PropertyMetadata(null));

        public ICommand ItemRightClickCommand
        {
            get => (ICommand)GetValue(ItemRightClickCommandProperty);
            set => SetValue(ItemRightClickCommandProperty, value);
        }

        public static readonly DependencyProperty ItemClickCommandProperty =
            DependencyProperty.Register(nameof(ItemClickCommand), typeof(ICommand), typeof(MeridianScheduler), new PropertyMetadata(null));

        public ICommand ItemClickCommand
        {
            get => (ICommand)GetValue(ItemClickCommandProperty);
            set => SetValue(ItemClickCommandProperty, value);
        }

        public static readonly DependencyProperty EmptySpaceRightClickCommandProperty =
            DependencyProperty.Register(nameof(EmptySpaceRightClickCommand), typeof(ICommand), typeof(MeridianScheduler), new PropertyMetadata(null));

        public ICommand EmptySpaceRightClickCommand
        {
            get => (ICommand)GetValue(EmptySpaceRightClickCommandProperty);
            set => SetValue(EmptySpaceRightClickCommandProperty, value);
        }

        /// <summary>Se ejecuta al hacer click sobre una fila de categoría (ej. una habitación) en el
        /// panel izquierdo del scheduler. Recibe el <see cref="SchedulerCategory"/> clickeado.</summary>
        public static readonly DependencyProperty CategoryClickCommandProperty =
            DependencyProperty.Register(nameof(CategoryClickCommand), typeof(ICommand), typeof(MeridianScheduler), new PropertyMetadata(null));

        public ICommand CategoryClickCommand
        {
            get => (ICommand)GetValue(CategoryClickCommandProperty);
            set => SetValue(CategoryClickCommandProperty, value);
        }

        public static readonly DependencyProperty SchedulerGridLinesProperty =
            DependencyProperty.Register(nameof(SchedulerGridLines), typeof(SchedulerGridLines), typeof(MeridianScheduler), new PropertyMetadata(SchedulerGridLines.All));

        public SchedulerGridLines SchedulerGridLines
        {
            get => (SchedulerGridLines)GetValue(SchedulerGridLinesProperty);
            set => SetValue(SchedulerGridLinesProperty, value);
        }

        public static readonly DependencyProperty CanRelocateItemsProperty =
            DependencyProperty.Register(nameof(CanRelocateItems), typeof(bool), typeof(MeridianScheduler), new PropertyMetadata(true));

        public bool CanRelocateItems
        {
            get => (bool)GetValue(CanRelocateItemsProperty);
            set => SetValue(CanRelocateItemsProperty, value);
        }

        public static readonly DependencyProperty CanResizeItemsProperty =
            DependencyProperty.Register(nameof(CanResizeItems), typeof(bool), typeof(MeridianScheduler), new PropertyMetadata(true));

        public bool CanResizeItems
        {
            get => (bool)GetValue(CanResizeItemsProperty);
            set => SetValue(CanResizeItemsProperty, value);
        }

        public static readonly DependencyProperty CategoryColumnWidthProperty =
            DependencyProperty.Register(nameof(CategoryColumnWidth), typeof(GridLength), typeof(MeridianScheduler), new PropertyMetadata(new GridLength(200.0)));

        public GridLength CategoryColumnWidth
        {
            get => (GridLength)GetValue(CategoryColumnWidthProperty);
            set => SetValue(CategoryColumnWidthProperty, value);
        }

        public static readonly DependencyProperty SchedulerLinesBorderThicknessProperty =
            DependencyProperty.Register(nameof(SchedulerLinesBorderThickness), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(1.0));

        public double SchedulerLinesBorderThickness
        {
            get => (double)GetValue(SchedulerLinesBorderThicknessProperty);
            set => SetValue(SchedulerLinesBorderThicknessProperty, value);
        }

        public static readonly DependencyProperty SchedulerLinesColorProperty =
            DependencyProperty.Register(nameof(SchedulerLinesColor), typeof(Brush), typeof(MeridianScheduler), new PropertyMetadata(new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xE5)))); // LightGray approx

        public Brush SchedulerLinesColor
        {
            get { return (Brush)GetValue(SchedulerLinesColorProperty); }
            set { SetValue(SchedulerLinesColorProperty, value); }
        }

        public static readonly DependencyProperty MinSubItemSizeProperty =
            DependencyProperty.Register("MinSubItemSize", typeof(double), typeof(MeridianScheduler), new PropertyMetadata(10.0));

        public double MinSubItemSize
        {
            get { return (double)GetValue(MinSubItemSizeProperty); }
            set { SetValue(MinSubItemSizeProperty, value); }
        }

        public static readonly DependencyProperty SubItemTemplateProperty =
            DependencyProperty.Register(nameof(SubItemTemplate), typeof(DataTemplate), typeof(MeridianScheduler), new PropertyMetadata(null));

        public DataTemplate SubItemTemplate
        {
            get { return (DataTemplate)GetValue(SubItemTemplateProperty); }
            set { SetValue(SubItemTemplateProperty, value); }
        }

        public static readonly DependencyProperty SubItemTemplateSelectorProperty =
            DependencyProperty.Register(nameof(SubItemTemplateSelector), typeof(DataTemplateSelector), typeof(MeridianScheduler), new PropertyMetadata(null));

        public DataTemplateSelector SubItemTemplateSelector
        {
            get { return (DataTemplateSelector)GetValue(SubItemTemplateSelectorProperty); }
            set { SetValue(SubItemTemplateSelectorProperty, value); }
        }

        private static void OnLayoutPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is MeridianScheduler scheduler)
            {
                scheduler.RefreshLayout();
            }
        }

        private void RebuildFlatCategories()
        {
            var flat = new List<SchedulerCategory>();
            if (Categories != null)
            {
                foreach (var item in Categories)
                {
                    if (item is SchedulerCategory cat)
                    {
                        FlattenRecursive(cat, flat);
                    }
                }
            }
            FlatCategories = flat;
            RefreshLayout();
        }

        private void FlattenRecursive(SchedulerCategory category, List<SchedulerCategory> list)
        {
            list.Add(category);
            if (category.Children != null)
            {
                foreach (var child in category.Children)
                {
                    FlattenRecursive(child, list);
                }
            }
        }

        #region Attached Properties for Items

        public static readonly DependencyProperty LeftProperty =
            DependencyProperty.RegisterAttached("Left", typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public static void SetLeft(DependencyObject element, double value) => element.SetValue(LeftProperty, value);
        public static double GetLeft(DependencyObject element) => (double)element.GetValue(LeftProperty);

        public static readonly DependencyProperty TopProperty =
            DependencyProperty.RegisterAttached("Top", typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public static void SetTop(DependencyObject element, double value) => element.SetValue(TopProperty, value);
        public static double GetTop(DependencyObject element) => (double)element.GetValue(TopProperty);

        public new static readonly DependencyProperty WidthProperty =
            DependencyProperty.RegisterAttached("Width", typeof(double), typeof(MeridianScheduler), new PropertyMetadata(0.0));

        public static void SetWidth(DependencyObject element, double value) => element.SetValue(WidthProperty, value);
        public static double GetWidth(DependencyObject element) => (double)element.GetValue(WidthProperty);

        public static readonly DependencyProperty ItemHeightProperty =
            DependencyProperty.RegisterAttached("ItemHeight", typeof(double), typeof(MeridianScheduler), new PropertyMetadata(30.0));

        public static void SetItemHeight(DependencyObject element, double value) => element.SetValue(ItemHeightProperty, value);
        public static double GetItemHeight(DependencyObject element) => (double)element.GetValue(ItemHeightProperty);

        #endregion

        #endregion

        // Visual Components
        private ScrollViewer? _headerScrollViewer;
        private ScrollViewer? _categoriesScrollViewer;
        private ScrollViewer? _contentScrollViewer;
        private Border? _headerGutter;
        private Border? _categoryGutter;
        private ItemsControl? _itemsControl;
        private ItemsControl? _categoriesItemsControl;

        // Guards against re-entrant ScrollChanged handlers when syncing the three ScrollViewers
        // (content/header/categories) with each other — without this, propagating an offset from
        // one to another can bounce back and forth (harmless here since WPF coalesces no-op offset
        // changes, but still wasteful and fragile to keep implicit).
        private bool _isSyncingScroll;

        // Drag & Drop / Resize State
        private bool _isDragging;
        private bool _isResizing;
        private Point _dragStartPoint;
        private double _originalLeft;
        private double _originalTop;
        private double _originalWidth;
        private FrameworkElement? _draggedContainer;
        private ISchedulerItem? _draggedItem;
        
        // State for Events
        private DateTime _originalStartDate;
        private DateTime _originalEndDate;
        private string _originalCategoryId = string.Empty;
        
        #region Events

        public event EventHandler<SchedulerItemEventArgs>? ItemAdded;
        public event EventHandler<SchedulerItemEventArgs>? ItemEdited;
        public event EventHandler<SchedulerItemEventArgs>? ItemDeleted;
        public event EventHandler<SchedulerItemEventArgs>? ItemClicked;
        public event EventHandler<SchedulerItemEventArgs>? ItemCategoryChanged;
        public event EventHandler<SchedulerItemEventArgs>? ItemDateChanged;
        public event EventHandler<SchedulerItemEventArgs>? ItemResized;
        public event EventHandler<SchedulerCategoryEventArgs>? CategoryClicked;

        #endregion

        public override void OnApplyTemplate()
        {
            if (_itemsControl != null)
                _itemsControl.ItemContainerGenerator.StatusChanged -= ItemContainersChanged;

            base.OnApplyTemplate();

            _headerScrollViewer = GetTemplateChild("PART_HeaderScrollViewer") as ScrollViewer;
            _categoriesScrollViewer = GetTemplateChild("PART_CategoriesScrollViewer") as ScrollViewer;
            _contentScrollViewer = GetTemplateChild("PART_ContentScrollViewer") as ScrollViewer;
            _headerGutter = GetTemplateChild("PART_HeaderGutter") as Border;
            _categoryGutter = GetTemplateChild("PART_CategoryGutter") as Border;
            _itemsControl = GetTemplateChild("PART_ItemsControl") as ItemsControl;
            _categoriesItemsControl = GetTemplateChild("PART_CategoriesItemsControl") as ItemsControl;

            if (_contentScrollViewer != null)
            {
                _contentScrollViewer.ScrollChanged += ContentScrollViewer_ScrollChanged;
                // Fix for Window Resize: ViewportWidth might not be updated yet when this.SizeChanged fires.
                // Listening to SizeChanged on the ScrollViewer ensures we capture the new available space.
                _contentScrollViewer.SizeChanged += (s, e) =>
                {
                     // Defer the refresh to ensure ViewportWidth is up to date
                     Dispatcher.InvokeAsync(() => RefreshLayout(), System.Windows.Threading.DispatcherPriority.Loaded);
                };
            }

            // The categories/rooms column and the header each have their own ScrollViewer (needed
            // so they can be pinned/gutter-adjusted independently) — before this fix, only the
            // content ScrollViewer pushed its offset out to the other two. Scrolling the mouse wheel
            // directly over the categories column (or the header) never fed back into the content
            // ScrollViewer, so that column could scroll on its own, out of sync with the rest of the
            // scheduler. Wiring ScrollChanged on these two as well, symmetric to the content one
            // above, makes every ScrollViewer keep the other two in lockstep no matter which one the
            // user actually scrolls.
            if (_categoriesScrollViewer != null)
            {
                _categoriesScrollViewer.ScrollChanged += CategoriesScrollViewer_ScrollChanged;
            }

            if (_headerScrollViewer != null)
            {
                _headerScrollViewer.ScrollChanged += HeaderScrollViewer_ScrollChanged;
            }

            if (_itemsControl != null)
            {
                _itemsControl.ItemContainerGenerator.StatusChanged += ItemContainersChanged;
                _itemsControl.Loaded += (s, e) => RefreshLayout();
                _itemsControl.PreviewMouseDown += ItemsControl_PreviewMouseDown;
                _itemsControl.PreviewMouseMove += ItemsControl_PreviewMouseMove;
                _itemsControl.PreviewMouseUp += ItemsControl_PreviewMouseUp;
                _itemsControl.PreviewMouseRightButtonUp += ItemsControl_PreviewMouseRightButtonUp;
            }

            if (_categoriesItemsControl != null)
            {
                _categoriesItemsControl.PreviewMouseLeftButtonUp += CategoriesItemsControl_PreviewMouseLeftButtonUp;
            }

            this.SizeChanged += (s, e) => 
            {
                 // Also defer here, just in case
                 Dispatcher.InvokeAsync(() => RefreshLayout(), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        private void ItemContainersChanged(object? sender, EventArgs e)
        {
            if (sender is ItemContainerGenerator { Status: GeneratorStatus.ContainersGenerated })
                Dispatcher.InvokeAsync(RefreshLayout, System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void ContentScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (!_isSyncingScroll)
            {
                _isSyncingScroll = true;
                try
                {
                    if (_headerScrollViewer != null)
                    {
                        _headerScrollViewer.ScrollToHorizontalOffset(e.HorizontalOffset);
                    }
                    if (_categoriesScrollViewer != null)
                    {
                        _categoriesScrollViewer.ScrollToVerticalOffset(e.VerticalOffset);
                    }
                }
                finally
                {
                    _isSyncingScroll = false;
                }
            }

            if (_contentScrollViewer == null) return;

             // Update Header Gutter (Vertical ScrollBar space)
            if (_headerGutter != null)
            {
                // Use ComputedVerticalScrollBarVisibility to know if the scrollbar is actually there.
                // We use ActualWidth of the scrollbar if possible, or SystemParameters.
                // But _contentScrollViewer.VerticalScrollBarWidth might be 0 if hidden?
                // Safest is SystemParameters.VerticalScrollBarWidth if Visible.
                
                bool isVisible = _contentScrollViewer.ComputedVerticalScrollBarVisibility == Visibility.Visible;
                _headerGutter.Width = isVisible ? SystemParameters.VerticalScrollBarWidth : 0;
            }

            // Update Category Gutter (Horizontal ScrollBar space)
            if (_categoryGutter != null)
            {
                bool isVisible = _contentScrollViewer.ComputedHorizontalScrollBarVisibility == Visibility.Visible;
                _categoryGutter.Height = isVisible ? SystemParameters.HorizontalScrollBarHeight : 0;
            }
        }

        // Mirrors the vertical offset back into the content ScrollViewer whenever the categories
        // (rooms) column scrolls on its own — e.g. the mouse wheel over that column, which the
        // ScrollViewer handles internally without ever going through ContentScrollViewer_ScrollChanged.
        private void CategoriesScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isSyncingScroll || _contentScrollViewer == null) return;

            _isSyncingScroll = true;
            try
            {
                _contentScrollViewer.ScrollToVerticalOffset(e.VerticalOffset);
            }
            finally
            {
                _isSyncingScroll = false;
            }
        }

        // Same idea as CategoriesScrollViewer_ScrollChanged, but for the header row (horizontal
        // scroll) — e.g. a trackpad/shift-wheel horizontal scroll performed with the mouse over the
        // date header instead of over the content area.
        private void HeaderScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_isSyncingScroll || _contentScrollViewer == null) return;

            _isSyncingScroll = true;
            try
            {
                _contentScrollViewer.ScrollToHorizontalOffset(e.HorizontalOffset);
            }
            finally
            {
                _isSyncingScroll = false;
            }
        }

        private void ItemsControl_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_itemsControl == null) return;
            
            var element = e.OriginalSource as FrameworkElement;
            var parentItem = FindParent<SchedulerItemControl>(element!);
            
            ISchedulerItem? clickedItem = null;
            if (parentItem != null)
            {
                clickedItem = parentItem.DataContext as ISchedulerItem;
            }

            var point = e.GetPosition(_itemsControl);
            double ppu = PixelsPerUnit > 0 ? PixelsPerUnit : 50;
            int dayOffset = (int)(point.X / ppu);
            DateTime clickedDate = StartDate.AddDays(dayOffset);

            string categoryId = string.Empty;

            if (RowHeight > 0 && FlatCategories is IList<SchedulerCategory> flatList)
            {
                int rowIndex = (int)(point.Y / RowHeight);
                if (rowIndex >= 0 && rowIndex < flatList.Count)
                {
                    var category = flatList[rowIndex];
                    categoryId = category.Id;
                }
            }

            if (clickedItem != null) categoryId = clickedItem.CategoryId;

            // 1. Custom Command Overrides
            if (clickedItem != null)
            {
                if (ItemRightClickCommand != null && ItemRightClickCommand.CanExecute(clickedItem))
                {
                    ItemRightClickCommand.Execute(clickedItem);
                    e.Handled = true;
                    return;
                }
            }
            else
            {
                if (EmptySpaceRightClickCommand != null)
                {
                    var args = new SchedulerEmptyClickArgs(clickedDate, categoryId);
                    if (EmptySpaceRightClickCommand.CanExecute(args))
                    {
                        EmptySpaceRightClickCommand.Execute(args);
                        e.Handled = true;
                        return;
                    }
                }
            }

            // 2. Default Behavior (if not handled by custom command)
            if (!CRUDFloatingMenu) return;

            if (!string.IsNullOrEmpty(categoryId))
            {
                 var menu = CreateContextMenu(clickedItem, clickedDate, categoryId);
                 if (menu != null)
                 {
                    menu.PlacementTarget = _itemsControl;
                    menu.IsOpen = true;
                    e.Handled = true;
                 }
            }
        }

        private ContextMenu CreateContextMenu(ISchedulerItem? item, DateTime date, string categoryId)
        {
            var menu = new ContextMenu();
            if (item != null)
            {
                var editItem = new MenuItem { Header = "Edit Item" };
                editItem.Click += (s, e) => EditItem(item);
                menu.Items.Add(editItem);

                var deleteItem = new MenuItem { Header = "Delete Item" };
                deleteItem.Click += (s, e) =>
                {
                    if (Items is IList list)
                    {
                       list.Remove(item);
                       RefreshLayout();
                       ItemDeleted?.Invoke(this, new SchedulerItemEventArgs(item));
                    }
                };
                menu.Items.Add(deleteItem);
            }
            else
            {
                 var addItem = new MenuItem { Header = "Add New Item" };
                 addItem.Click += (s, e) => RequestAddItem(date, categoryId);
                 menu.Items.Add(addItem);
            }
            return menu;
        }

        private void ItemsControl_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;

            var element = e.OriginalSource as FrameworkElement;
            if (element != null && element.Name == "PART_ResizeGripper" && CanResizeItems)
            {
                 var itemControl = element.TemplatedParent as SchedulerItemControl;
                 if (itemControl == null) itemControl = System.Windows.Media.VisualTreeHelper.GetParent(element) as SchedulerItemControl; 
                 if (itemControl == null) {
                    var p = System.Windows.Media.VisualTreeHelper.GetParent(element);
                    while(p != null && !(p is SchedulerItemControl)) p = System.Windows.Media.VisualTreeHelper.GetParent(p);
                    itemControl = p as SchedulerItemControl;
                 }

                 if (itemControl != null)
                 {
                    var container = System.Windows.Media.VisualTreeHelper.GetParent(itemControl) as FrameworkElement;
                    if (container != null && container.DataContext is ISchedulerItem item)
                    {
                        _isResizing = true;
                        _draggedContainer = container;
                        _draggedItem = item;
                        _dragStartPoint = e.GetPosition(_itemsControl!);
                        _originalWidth = GetWidth(container);

                        // Capture State
                        _originalStartDate = item.StartDate;
                        _originalEndDate = item.EndDate;
                        _originalCategoryId = item.CategoryId;

                        _itemsControl?.CaptureMouse();
                        e.Handled = true;
                        return;
                    }
                 }
            }

            var dObj = e.OriginalSource as DependencyObject;
            while (dObj != null && !(dObj is SchedulerItemControl))
            {
                dObj = System.Windows.Media.VisualTreeHelper.GetParent(dObj);
            }

            if (dObj is SchedulerItemControl ic)
            {
                // Removed early return for !CanRelocateItems to allow Click detection

                var container = System.Windows.Media.VisualTreeHelper.GetParent(ic) as FrameworkElement; 
                if (container == null) return;

                _draggedContainer = container;
                _draggedItem = container.DataContext as ISchedulerItem;
                
                if (_draggedItem != null)
                {
                    // Only set _isDragging if allowed
                    if (CanRelocateItems)
                    {
                        _isDragging = true;
                    }

                    _dragStartPoint = e.GetPosition(_itemsControl!);
                    _originalLeft = GetLeft(container);
                    _originalTop = GetTop(container);

                    // Capture State
                    _originalStartDate = _draggedItem.StartDate;
                    _originalEndDate = _draggedItem.EndDate;
                    _originalCategoryId = _draggedItem.CategoryId;

                    _itemsControl?.CaptureMouse();
                    e.Handled = true;
                }
            }
        }

        private void ItemsControl_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_itemsControl == null) return;
            var currentPoint = e.GetPosition(_itemsControl);
            var deltaX = currentPoint.X - _dragStartPoint.X;

            if (_isResizing && _draggedContainer != null)
            {
                var newWidth = Math.Max(PixelsPerUnit, _originalWidth + deltaX);
                SetWidth(_draggedContainer, newWidth);
            }
            else if (_isDragging && _draggedContainer != null)
            {
                var deltaY = currentPoint.Y - _dragStartPoint.Y;
                SetLeft(_draggedContainer, _originalLeft + deltaX);
                SetTop(_draggedContainer, _originalTop + deltaY);
            }
        }

        private void ItemsControl_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            // We check _draggedItem because _isDragging might be false if CanRelocateItems=False
            if (_draggedItem != null && _draggedContainer != null)
            {
                _itemsControl?.ReleaseMouseCapture();
                if (_itemsControl == null) return;

                var currentPoint = e.GetPosition(_itemsControl);
                var deltaX = currentPoint.X - _dragStartPoint.X;
                var deltaY = currentPoint.Y - _dragStartPoint.Y;

                // Check for Click (Micro-movement)
                double dragThreshold = 3.0;
                if (Math.Abs(deltaX) < dragThreshold && Math.Abs(deltaY) < dragThreshold)
                {
                    // It was a click, not a drag
                    if (_draggedItem != null)
                    {
                        ItemClicked?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                        
                        if (ItemClickCommand != null && ItemClickCommand.CanExecute(_draggedItem))
                        {
                            ItemClickCommand.Execute(_draggedItem);
                        }
                    }
                }
                else
                {
                    // It was a legit drag/resize
                    double ppu = PixelsPerUnit > 0 ? PixelsPerUnit : 50;

                    if (_isResizing)
                    {
                        var daysChanged = Math.Round(deltaX / ppu);
                        if (daysChanged != 0)
                        {
                            var newEnd = _draggedItem.EndDate.AddDays(daysChanged);
                            // Only allow change if end > start
                            if (newEnd > _draggedItem.StartDate)
                            {
                                 _draggedItem.EndDate = newEnd;
                                 ItemEdited?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                                 ItemResized?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                            }
                        }
                    }
                    else if (_isDragging)
                    {
                        var daysChanged = Math.Round(deltaX / ppu);
                        bool datesChanged = false;
                        if (Math.Abs(daysChanged) > 0)
                        {
                            _draggedItem.StartDate = _draggedItem.StartDate.AddDays(daysChanged);
                            _draggedItem.EndDate = _draggedItem.EndDate.AddDays(daysChanged);
                            datesChanged = true;
                        }

                        var newTop = _originalTop + deltaY;
                        var rowIndex = (int)Math.Round(newTop / RowHeight);
                        bool categoryChanged = false;

                        if (rowIndex >= 0 && FlatCategories is IList<SchedulerCategory> flatList)
                        {
                            if (rowIndex < flatList.Count)
                            {
                                var newCategory = flatList[rowIndex];
                                if (newCategory.Id != _draggedItem.CategoryId)
                                {
                                    _draggedItem.CategoryId = newCategory.Id;
                                    categoryChanged = true;
                                }
                            }
                        }

                        if (datesChanged || categoryChanged)
                        {
                             ItemEdited?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                        }

                        if (datesChanged)
                        {
                             ItemDateChanged?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                        }
                        if (categoryChanged)
                        {
                             ItemCategoryChanged?.Invoke(this, new SchedulerItemEventArgs(_draggedItem));
                        }
                    }
                }

                _isDragging = false;
                _isResizing = false;
                _draggedContainer = null;
                _draggedItem = null;
                RefreshLayout();
            }


        }

        public void RequestAddItem(DateTime date, string categoryId)
        {
            var newItem = new SimpleSchedulerItem
            {
                StartDate = date,
                EndDate = date.AddDays(1),
                CategoryId = categoryId,
                Title = "New Item"
            };

            var editor = new SchedulerItemEditor 
            { 
                Item = newItem,
                Categories = FlatCategories as IEnumerable<SchedulerCategory>,
                TitleText = "Add New Item" 
            };

            if (editor.ShowDialog() == true)
            {
                if (Items is IList list)
                {
                    list.Add(newItem);
                    RefreshLayout();
                    ItemAdded?.Invoke(this, new SchedulerItemEventArgs(newItem));
                }
            }
        }

        public void EditItem(ISchedulerItem item)
        {
            var editor = new SchedulerItemEditor 
            { 
                Item = item,
                Categories = FlatCategories as IEnumerable<SchedulerCategory>,
                TitleText = "Edit Item"
            };

            if (editor.ShowDialog() == true)
            {
                RefreshLayout();
                ItemEdited?.Invoke(this, new SchedulerItemEventArgs(item));
            }
        }
        
        private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T t) return t;
                child = System.Windows.Media.VisualTreeHelper.GetParent(child);
            }
            return null;
        }

        // Click sobre una fila de categoría (ej. una habitación) en el panel izquierdo — a diferencia
        // de los items (que son un Control propio, SchedulerItemControl), cada fila de categoría es
        // solo el Border raíz del DataTemplate del ItemsControl, así que se ubica subiendo por el
        // árbol visual hasta encontrar el primer FrameworkElement cuyo DataContext sea SchedulerCategory.
        private void CategoriesItemsControl_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            var category = FindDataContext<SchedulerCategory>(e.OriginalSource as DependencyObject);
            if (category == null) return;

            if (CategoryClickCommand != null && CategoryClickCommand.CanExecute(category))
            {
                CategoryClickCommand.Execute(category);
            }

            CategoryClicked?.Invoke(this, new SchedulerCategoryEventArgs(category));
        }

        private static TData? FindDataContext<TData>(DependencyObject? start) where TData : class
        {
            var current = start;
            while (current != null)
            {
                if (current is FrameworkElement fe && fe.DataContext is TData data)
                    return data;

                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }
            return null;
        }

        public void RefreshLayout()
        {
            if (_itemsControl == null || Items == null || Categories == null) return;
            
            if (FlatCategories == null) RebuildFlatCategories();

            CalculateLayoutParameters();

            var flatList = FlatCategories as IList<SchedulerCategory>;
            if (flatList == null) return;

            var itemsByCategory = new  Dictionary<string, List<ISchedulerItem>>();
            foreach (var item in Items)
            {
                if (item is ISchedulerItem schedulerItem)
                {
                    if (!itemsByCategory.ContainsKey(schedulerItem.CategoryId))
                        itemsByCategory[schedulerItem.CategoryId] = new List<ISchedulerItem>();
                    itemsByCategory[schedulerItem.CategoryId].Add(schedulerItem);
                }
            }

            int daysInView = 7;
             switch(ViewType)
            {
                case SchedulerViewType.Week: daysInView = 7; break;
                case SchedulerViewType.Fortnight: daysInView = 14; break;
                case SchedulerViewType.FifteenDays: daysInView = 15; break;
                case SchedulerViewType.Month: daysInView = DateTime.DaysInMonth(StartDate.Year, StartDate.Month); break;
                case SchedulerViewType.Year: daysInView = 365; break;
            }
            DateTime viewStart = StartDate;
            DateTime viewEnd = StartDate.AddDays(daysInView);

            double maxRight = 0;
            double ppu = PixelsPerUnit;

            for(int i=0; i<flatList.Count; i++)
            {
                var cat = flatList[i];
                var rowTop = i * RowHeight;

                if (itemsByCategory.TryGetValue(cat.Id, out var catItems))
                {
                    if (catItems.Any())
                    {
                        catItems.Sort((a, b) => a.StartDate.CompareTo(b.StartDate));
                        var tracks = new List<List<ISchedulerItem>>();

                        foreach (var item in catItems)
                        {
                            if (item.EndDate <= viewStart || item.StartDate >= viewEnd)
                                continue;

                            bool placed = false;
                            foreach (var track in tracks)
                            {
                                var lastItem = track.Last();
                                if (lastItem.EndDate <= item.StartDate) 
                                {
                                    track.Add(item);
                                    placed = true;
                                    break;
                                }
                            }
                            if (!placed) tracks.Add(new List<ISchedulerItem> { item });
                        }

                        int trackCount = tracks.Count;
                        double availableHeight = RowHeight - 4; 
                        double itemHeight = trackCount > 0 ? availableHeight / trackCount : availableHeight;

                        for (int t = 0; t < tracks.Count; t++)
                        {
                            var track = tracks[t];
                            foreach (var item in track)
                            {
                                var container = _itemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                                if (container == null) continue;

                                DateTime effectiveStart = item.StartDate < viewStart ? viewStart : item.StartDate;
                                DateTime effectiveEnd = item.EndDate > viewEnd ? viewEnd : item.EndDate;

                                var daysOffset = (effectiveStart - viewStart).TotalDays;
                                var left = daysOffset * ppu;
                                var duration = (effectiveEnd - effectiveStart).TotalDays;
                                if (duration <= 0) duration = 0;

                                var width = Math.Min(Math.Max(duration * ppu, MinimumItemWidth), ContentTotalWidth - left);

                                if (width <= 0) 
                                {
                                    SetWidth(container, 0); 
                                    continue;
                                }

                                SetLeft(container, left);
                                SetWidth(container, width);

                                if (left + width > maxRight) maxRight = left + width;

                                double trackTop = rowTop + 2 + (t * itemHeight);
                                SetTop(container, trackTop);
                                SetItemHeight(container, Math.Max(2, itemHeight - 2)); 
                            }
                        }
                    }
                }
            }

            if (_itemsControl != null)
            {
                 // STRICT WIDTH: Do not use maxRight. The scheduler grid must match the headers exactly.
                 // The items are clipped if they go beyond.
                 // The width is strictly PixelsPerUnit * VisibleDays, which we stored in ContentTotalWidth.
                 
                 _itemsControl.Width = ContentTotalWidth;
                 
                 // Explicitly hide any items that were NOT part of the view logic above.
                 // We iterated 'flatList' -> 'itemsByCategory'.
                 // But we should also ensure any other containers are hidden or collapsed.
                 // Actually, simpler: Iterate all containers for loaded items and if not placed, hide them?
                 // Or better: In the loop above, we only touched items in view.
                 // The easiest way is to iterate ALL items in the category buckets, and if not in view range, Collapsed.
                 
                 foreach (var kvp in itemsByCategory)
                 {
                     foreach (var item in kvp.Value)
                     {
                         if (item.EndDate <= viewStart || item.StartDate >= viewEnd)
                         {
                             var container = _itemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                             if (container != null)
                             {
                                 container.Visibility = Visibility.Collapsed;
                             }
                             continue;
                         }
                         
                         // If in view, ensure Visible (it might have been collapsed before)
                         var visibleContainer = _itemsControl.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
                         if (visibleContainer != null && visibleContainer.Visibility != Visibility.Visible)
                         {
                             visibleContainer.Visibility = Visibility.Visible;
                         }
                     }
                 }
            }
        }

        public static readonly DependencyProperty MinColumnWidthProperty =
             DependencyProperty.Register(nameof(MinColumnWidth), typeof(double), typeof(MeridianScheduler), new PropertyMetadata(20.0, OnLayoutPropertyChanged));

        public double MinColumnWidth
        {
            get => (double)GetValue(MinColumnWidthProperty);
            set => SetValue(MinColumnWidthProperty, value);
        }

        public static readonly DependencyProperty MinimumItemWidthProperty = DependencyProperty.Register(
            nameof(MinimumItemWidth), typeof(double), typeof(MeridianScheduler),
            new PropertyMetadata(0.0, OnLayoutPropertyChanged), value => value is double width && double.IsFinite(width) && width >= 0);

        public double MinimumItemWidth
        {
            get => (double)GetValue(MinimumItemWidthProperty);
            set => SetValue(MinimumItemWidthProperty, value);
        }

        public void ScrollToStart() => _contentScrollViewer?.ScrollToLeftEnd();

        private void CalculateLayoutParameters()
        {
             // Use ViewportWidth from content scroller if available to account for scrollbars
             double availableWidth = _contentScrollViewer != null && _contentScrollViewer.ViewportWidth > 0 
                                     ? _contentScrollViewer.ViewportWidth 
                                     : ActualWidth;

             if (availableWidth <= 0) return;

             int daysInView = 7;
             switch(ViewType)
             {
                 case SchedulerViewType.Week: daysInView = 7; break;
                 case SchedulerViewType.Fortnight: daysInView = 14; break;
                 case SchedulerViewType.FifteenDays: daysInView = 15; break;
                 case SchedulerViewType.Month: daysInView = DateTime.DaysInMonth(StartDate.Year, StartDate.Month); break;
                 case SchedulerViewType.Year: daysInView = 365; break;
             }
             
             VisibleDays = daysInView;

             // Calculate PPU to fit window
             double ppu = availableWidth / daysInView;
             
             // Enforce MinColumnWidth strict logic
             // If fitting to window results in columns narrower than MinColumnWidth, we clip to MinColumnWidth.
             // This forces the content to be wider than the available area -> Scrollbar appears.
             // Otherwise, we use the exact window-fit PPU -> No Scrollbar.
             
             if (ppu < MinColumnWidth)
             {
                 ppu = MinColumnWidth;
             }
             
             PixelsPerUnit = ppu;
             
             // Calculate Strict Total Width
             ContentTotalWidth = PixelsPerUnit * VisibleDays;
             
             // Dynamic Row Height
             // Use ViewportHeight to exclude horizontal scrollbar if present
             double viewportHeight = _contentScrollViewer != null && _contentScrollViewer.ViewportHeight > 0
                                     ? _contentScrollViewer.ViewportHeight
                                     : (ActualHeight - HeaderHeight);

             // Safety buffer
             double availableHeight = viewportHeight; 
             int categoryCount = FlatCategories is IList list ? list.Count : 0;
             
             if (categoryCount > 0)
             {
                 double calculatedHeight = availableHeight / categoryCount;
                 // Snap row height to integer to avoid blurry borders
                 calculatedHeight = Math.Floor(calculatedHeight);
                 
                 RowHeight = Math.Max(MinRowHeight, Math.Min(MaxRowHeight, calculatedHeight));
             }
             else
             {
                 RowHeight = MinRowHeight;
             }
        }
    }
}
