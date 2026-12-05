using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using BusinessLite.Spike;

namespace BusinessLite.WpfSpike;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Contains("--smoke")) return Benchmark.Run("Wpf",args);
        var clock=Stopwatch.StartNew();
        int size=args.Contains("--small")?500:50000;
        using var store=new Store(Benchmark.Fixture("Wpf",size),size);
        if(args.Contains("--prepare")) return 0;
        var app=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
        return app.Run(CreateWindow(store,clock));
    }

    private static Window CreateWindow(Store store, Stopwatch startup)
    {
        var window=new Window {Title="BusinessLite WPF Spike",Width=1024,Height=768};
        var search=new TextBox {Height=32};
        var products=new ListBox();
        var cart=new ListBox();
        var items=new List<Product>();
        var add=new Button {Content="Add selected",Height=40};
        var pay=new Button {Content="Post test bill",Height=40};
        var second=new Button {Content="Open second window",Height=40};
        var status=new TextBlock {Height=35};
        var left=new DockPanel();
        DockPanel.SetDock(search,Dock.Top);left.Children.Add(search);
        DockPanel.SetDock(add,Dock.Bottom);left.Children.Add(add);left.Children.Add(products);
        var right=new DockPanel();
        DockPanel.SetDock(status,Dock.Bottom);right.Children.Add(status);
        DockPanel.SetDock(second,Dock.Bottom);right.Children.Add(second);
        DockPanel.SetDock(pay,Dock.Bottom);right.Children.Add(pay);right.Children.Add(cart);
        var layout=new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(61,GridUnitType.Star)});
        layout.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(39,GridUnitType.Star)});
        Grid.SetColumn(right,1);layout.Children.Add(left);layout.Children.Add(right);window.Content=layout;
        void Search()
        {
            var clock=Stopwatch.StartNew();
            products.ItemsSource=store.Search(search.Text);
            Benchmark.Snapshot("Wpf","search-bind",clock);
        }
        search.TextChanged+=(_,_)=>Search();
        add.Click+=(_,_)=>{if(products.SelectedItem is Product p){items.Add(p);cart.Items.Add(p);}};
        pay.Click+=(_,_)=>{
            try {
                var clock=Stopwatch.StartNew();
                long id=store.Checkout(items);
                Benchmark.Snapshot("Wpf","checkout",clock);
                items.Clear();cart.Items.Clear();status.Text=$"Test bill {id} posted";
            }catch(Exception ex){status.Text=ex.Message;}
        };
        second.Click+=(_,_)=>{var child=CreateWindow(store,Stopwatch.StartNew());child.Owner=window;child.Show();};
        window.ContentRendered+=(_,_)=>{Search();search.Focus();Benchmark.Snapshot("Wpf","rendered",startup);};
        return window;
    }
}
