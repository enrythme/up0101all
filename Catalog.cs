using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ShoeStore;

internal record Product(int Id, string Article, string Name, string Category, string Description, string Maker,
    string Supplier, long Price, string Unit, long Quantity, int Discount, string Photo, string Range, string Sizes)
{
    public string SearchText => string.Join(" ", Article, Name, Category, Description, Maker, Supplier, Unit, Range, Sizes, Photo);
    public static List<Product> Load(Db db) => db.Rows("""
        SELECT p.id,p.article,p.name,c.name,p.description,m.name,s.name,p.price_kopecks,u.name,
               coalesce(sum(st.quantity),0),p.discount,p.photo,p.size_range,group_concat(st.size,', ')
        FROM product p JOIN category c ON c.id=p.category_id JOIN maker m ON m.id=p.maker_id
        JOIN supplier s ON s.id=p.supplier_id JOIN unit u ON u.id=p.unit_id
        LEFT JOIN stock st ON st.product_id=p.id GROUP BY p.id ORDER BY p.id
        """).Select(r => new Product(int.Parse(r[0]),r[1],r[2],r[3],r[4],r[5],r[6],long.Parse(r[7]),
            r[8],long.Parse(r[9]),int.Parse(r[10]),r[11],r[12],r[13])).ToList();
}

internal sealed class ShopWindow : Window
{
    readonly Db db;
    string role = "";
    string person = "";
    List<Product> products = new();
    readonly StackPanel cards = new();
    readonly TextBox search = new() { Width = 200 };
    readonly ComboBox supplier = new() { MinWidth = 140 };
    readonly ComboBox sort = new() { MinWidth = 150 };
    bool Admin => role == "Администратор";
    bool Staff => Admin || role == "Менеджер";

    public ShopWindow(Db db)
    {
        this.db = db;
        Ui.Setup(this,"Вход",1040,740);
        search.TextChanged += (_, _) => Refresh();
        sort.SelectionChanged += (_, _) => Refresh();
        supplier.SelectionChanged += (_, _) => Refresh();
        Login();
    }
    void Login()
    {
        Title = "Вход — ООО «Обувь»";
        role = "";
        person = "";
        var form = new StackPanel { Width = 340, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        form.Children.Add(new Image { Source = Ui.Picture("Icon.png"), Height = 96, Stretch = Stretch.Uniform });
        form.Children.Add(Ui.Text("Вход в ООО «Обувь»",30));
        var login = new TextBox();
        var password = new PasswordBox();
        Ui.Field(form,"Логин",login);
        Ui.Field(form,"Пароль",password);
        var enter = Ui.Button("Войти",() =>
        {
            var rows = db.Rows("SELECT r.name,a.full_name,a.salt,a.password_hash FROM account a JOIN role r ON r.id=a.role_id WHERE login=?",login.Text.Trim());
            if (rows.Count == 0 || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(rows[0][3]),
                Rfc2898DeriveBytes.Pbkdf2(password.Password,Convert.FromHexString(rows[0][2]),120000,HashAlgorithmName.SHA256,32)))
            {
                MessageBox.Show("Проверьте логин, пароль и раскладку клавиатуры. Затем повторите вход.","Ошибка входа",MessageBoxButton.OK,MessageBoxImage.Warning);
                return;
            }
            role = rows[0][0];
            person = rows[0][1];
            Catalog(true);
        },true);
        enter.IsDefault = true;
        form.Children.Add(enter);
        form.Children.Add(Ui.Button("Войти как гость",() => Catalog(true)));
        Content = form;
        login.Focus();
    }
    void Catalog(bool reset)
    {
        Title = "Каталог товаров — ООО «Обувь»";
        var root = new DockPanel();
        var header = new DockPanel { Background = Ui.Secondary, LastChildFill = true, Margin = new Thickness(0,0,0,6) };
        var user = Ui.Text(person == "" ? "Гость" : person + "  ·  " + role);
        user.Margin = new Thickness(10);
        DockPanel.SetDock(user,Dock.Right);
        header.Children.Add(user);
        header.Children.Add(new Image { Source = Ui.Picture("Icon.png"), Width = 60, Height = 54, Margin = new Thickness(8,3,14,3) });
        header.Children.Add(Ui.Text("Каталог товаров",27));
        DockPanel.SetDock(header,Dock.Top);
        root.Children.Add(header);
        var actions = new WrapPanel();
        actions.Children.Add(Ui.Button("Выйти",Login));
        if (Staff)
            actions.Children.Add(Ui.Button("Заказы",() => new OrderWindow(db,Admin,person) { Owner = this }.ShowDialog()));
        if (Admin)
            actions.Children.Add(Ui.Button("Добавить товар",() => Edit(null),true));
        DockPanel.SetDock(actions,Dock.Top);
        root.Children.Add(actions);
        if (Staff)
        {
            var filters = new WrapPanel { Margin = new Thickness(8) };
            foreach (var (label,control) in new (string,Control)[] { ("Поиск",search),("Поставщик",supplier),("Остаток",sort) })
            {
                if (control.Parent is Panel old)
                    old.Children.Remove(control);
                filters.Children.Add(new Label { Content = label, Target = control });
                filters.Children.Add(control);
            }
            if (reset)
            {
                search.Clear();
                supplier.ItemsSource = new[]{"Все поставщики"}.Concat(db.Rows("SELECT name FROM supplier ORDER BY name").Select(r=>r[0]));
                supplier.SelectedIndex = 0;
                sort.ItemsSource = new[]{"Без сортировки","По возрастанию","По убыванию"};
                sort.SelectedIndex = 0;
            }
            DockPanel.SetDock(filters,Dock.Top);
            root.Children.Add(filters);
        }
        if (cards.Parent is ScrollViewer oldViewer)
            oldViewer.Content = null;
        root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        products = Product.Load(db);
        Refresh();
    }
    void Edit(Product? item)
    {
        if (Admin && new ProductWindow(db,item) { Owner = this }.ShowDialog() == true)
        {
            products = Product.Load(db);
            Refresh();
        }
    }
    void Refresh()
    {
        var result = products.AsEnumerable();
        if (Staff)
        {
            var terms = search.Text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            result = result.Where(p=>terms.All(t=>p.SearchText.Contains(t,StringComparison.CurrentCultureIgnoreCase)));
            if (supplier.SelectedIndex > 0)
                result = result.Where(p=>p.Supplier == supplier.SelectedItem?.ToString());
            result = sort.SelectedIndex switch { 1 => result.OrderBy(p=>p.Quantity), 2 => result.OrderByDescending(p=>p.Quantity), _ => result };
        }
        cards.Children.Clear();
        foreach (var p in result)
            cards.Children.Add(Card(p));
        if (cards.Children.Count == 0)
            cards.Children.Add(Ui.Text("По заданным условиям товаров нет."));
    }
    FrameworkElement Card(Product p)
    {
        var panel = new DockPanel();
        var image = new Image { Source = Ui.Picture(p.Photo), Width = 120, Height = 94, Margin = new Thickness(0,0,14,0), Stretch = Stretch.Uniform };
        panel.Children.Add(image);
        var discount = Ui.Text(p.Discount + " %",25);
        discount.Width = 78;
        DockPanel.SetDock(discount,Dock.Right);
        panel.Children.Add(discount);
        var details = new StackPanel();
        details.Children.Add(Ui.Text(p.Category + "  |  " + p.Name,21));
        details.Children.Add(Ui.Text(p.Description));
        details.Children.Add(Ui.Text($"Производитель: {p.Maker}     Поставщик: {p.Supplier}"));
        details.Children.Add(Ui.Text($"Артикул: {p.Article}     Остаток: {p.Quantity} {p.Unit}     Размеры: {p.Sizes}"));
        var price = Ui.Text("Цена: ");
        var original = new Run((p.Price / 100m).ToString("N2") + " ₽");
        price.Inlines.Add(original);
        if (p.Discount > 0)
        {
            original.Foreground = Brushes.Red;
            original.TextDecorations = TextDecorations.Strikethrough;
            price.Inlines.Add(new Run("   " + (p.Price * (100m-p.Discount)/10000m).ToString("N2") + " ₽") { Foreground=Brushes.Black });
        }
        details.Children.Add(price);
        panel.Children.Add(details);
        var color = p.Quantity == 0 ? Brushes.LightBlue : p.Discount > 15 ? Brushes.SeaGreen : Brushes.White;
        if (!Admin)
            return new Border { Child = panel, Padding = new Thickness(10), Margin = new Thickness(5,2,5,2), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = color };
        var button = Ui.Button("",()=>Edit(p));
        button.Background = color;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Content = panel;
        button.ToolTip = "Редактировать товар";
        return button;
    }
}
