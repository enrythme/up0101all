using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ShoeStore;

internal sealed class ProductWindow : Window
{
    readonly Db db;
    readonly Product? product;
    readonly TextBox article = new(), name = new(), description = new(), price = new(), discount = new(), range = new();
    readonly TextBox stock = new() { AcceptsReturn = true, MinHeight = 58 };
    readonly ComboBox category, maker, supplier, unit;
    readonly Image preview = new() { Width = 180, Height = 115, Stretch = Stretch.Uniform };
    BitmapSource? newPhoto;

    public ProductWindow(Db db, Product? product)
    {
        this.db = db;
        this.product = product;
        Ui.Setup(this,product == null ? "Добавление товара" : "Редактирование товара",680,810);
        var root = new DockPanel { Margin = new Thickness(18,10,18,10) };
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Button("Назад",Close));
        if (product != null)
            buttons.Children.Add(Ui.Button("Удалить товар",Delete));
        buttons.Children.Add(Ui.Button("Сохранить",Save,true));
        DockPanel.SetDock(buttons,Dock.Bottom);
        root.Children.Add(buttons);
        var form = new StackPanel();
        form.Children.Add(preview);
        preview.Source = Ui.Picture(product?.Photo ?? "");
        form.Children.Add(Ui.Button("Выбрать фото",ChoosePhoto));
        if (product != null)
            Ui.Field(form,"ID",new TextBox { Text = product.Id.ToString(), IsReadOnly = true });
        Ui.Field(form,"Артикул",article);
        Ui.Field(form,"Наименование",name);
        category = Lookup(form,"Категория","category",product?.Category);
        Ui.Field(form,"Описание",description);
        maker = Lookup(form,"Производитель","maker",product?.Maker);
        supplier = Lookup(form,"Поставщик","supplier",product?.Supplier);
        Ui.Field(form,"Цена, ₽",price);
        unit = Lookup(form,"Единица измерения","unit",product?.Unit);
        Ui.Field(form,"Размерный ряд",range);
        Ui.Field(form,"Остатки по размерам (размер и количество через пробел, каждый размер с новой строки)",stock);
        Ui.Field(form,"Действующая скидка, %",discount);
        article.Text = product?.Article ?? "";
        name.Text = product?.Name ?? "";
        description.Text = product?.Description ?? "";
        price.Text = ((product?.Price ?? 0)/100m).ToString("0.00");
        discount.Text = (product?.Discount ?? 0).ToString();
        range.Text = product?.Range ?? "";
        if (product != null)
            stock.Text = string.Join(Environment.NewLine,db.Rows("SELECT size,quantity FROM stock WHERE product_id=? ORDER BY size",product.Id).Select(x=>string.Join(" ",x)));
        root.Children.Add(new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
    }
    ComboBox Lookup(Panel form,string title,string table,string? selected)
    {
        var box = new ComboBox { ItemsSource = db.Rows($"SELECT name FROM {table} ORDER BY name").Select(x=>x[0]).ToList() };
        box.SelectedItem = selected;
        if (selected == null)
            box.SelectedIndex = 0;
        Ui.Field(form,title,box);
        return box;
    }
    void ChoosePhoto()
    {
        var dialog = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp" };
        if (dialog.ShowDialog(this) != true)
            return;
        using var stream = File.OpenRead(dialog.FileName);
        var image = BitmapFrame.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        double scale = Math.Min(1,Math.Min(300.0/image.PixelWidth,200.0/image.PixelHeight));
        newPhoto = new TransformedBitmap(image,new ScaleTransform(scale,scale));
        newPhoto.Freeze();
        preview.Source = newPhoto;
    }
    void Save()
    {
        if (new[] {article,name,description,range}.Any(t=>string.IsNullOrWhiteSpace(t.Text)))
            throw new ArgumentException("Заполните артикул, название, описание и размерный ряд.");
        if (!decimal.TryParse(price.Text.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var amount)
            || amount < 0 || amount > long.MaxValue / 100m || decimal.Round(amount,2) != amount)
            throw new ArgumentException("Введите неотрицательную цену с точностью до копеек.");
        if (!int.TryParse(discount.Text,out var percent) || percent < 0 || percent > 100)
            throw new ArgumentException("Укажите целую скидку от 0 до 100.");
        var sizes = new Dictionary<int,int>();
        foreach (var line in stock.Text.Split('\n',StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 2 || !int.TryParse(fields[0],out var size) || size <= 0 ||
                !int.TryParse(fields[1],out var count) || count < 0 || !sizes.TryAdd(size,count))
                throw new ArgumentException("Введите для каждого размера одну строку, например «38 5». Количество должно быть целым и неотрицательным.");
        }
        if (sizes.Count == 0)
            throw new ArgumentException("Укажите хотя бы один размер и его остаток. При отсутствии товара введите количество 0.");
        var duplicate = db.Rows("SELECT id FROM product WHERE article=? AND id<>?",article.Text.Trim(),product?.Id ?? 0);
        if (duplicate.Count != 0)
            throw new ArgumentException("Этот артикул занят. Укажите уникальный артикул.");
        var photo = newPhoto == null ? product?.Photo ?? "" : Guid.NewGuid().ToString("N")+".png";
        try
        {
            if (newPhoto != null)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(newPhoto));
                using var output = File.Create(Path.Combine(Ui.Images,photo));
                encoder.Save(output);
            }
            db.InTransaction(() =>
            {
                var id = product?.Id ?? int.Parse(db.Scalar("SELECT coalesce(max(id),0)+1 FROM product"));
                db.Execute("""
                    INSERT INTO product(id,article,name,description,price_kopecks,discount,size_range,photo,category_id,maker_id,supplier_id,unit_id)
                    VALUES(?,?,?,?,?,?,?,NULLIF(?,''),(SELECT id FROM category WHERE name=?),(SELECT id FROM maker WHERE name=?),
                    (SELECT id FROM supplier WHERE name=?),(SELECT id FROM unit WHERE name=?))
                    ON CONFLICT(id) DO UPDATE SET article=excluded.article,name=excluded.name,description=excluded.description,
                    price_kopecks=excluded.price_kopecks,discount=excluded.discount,size_range=excluded.size_range,photo=excluded.photo,
                    category_id=excluded.category_id,maker_id=excluded.maker_id,supplier_id=excluded.supplier_id,unit_id=excluded.unit_id
                    """,id,article.Text.Trim(),name.Text.Trim(),description.Text.Trim(),(long)(amount*100),percent,range.Text.Trim(),
                    photo,category.SelectedItem,maker.SelectedItem,supplier.SelectedItem,unit.SelectedItem);
                db.Execute("DELETE FROM stock WHERE product_id=?",id);
                foreach (var pair in sizes)
                    db.Execute("INSERT INTO stock(product_id,size,quantity) VALUES(?,?,?)",id,pair.Key,pair.Value);
            });
        }
        catch
        {
            if (newPhoto != null)
                File.Delete(Path.Combine(Ui.Images,photo));
            throw;
        }
        if (newPhoto != null)
            CleanOldPhoto();
        DialogResult = true;
    }
    void CleanOldPhoto()
    {
        if (product == null || string.IsNullOrEmpty(product.Photo) || db.Rows("SELECT 1 FROM product WHERE photo=?",product.Photo).Count > 0)
            return;
        try
        {
            File.Delete(Path.Combine(Ui.Images,Path.GetFileName(product.Photo)));
        }
        catch (IOException e)
        {
            Ui.Notice("Данные сохранены. Освободите старый файл фотографии и удалите его вручную. " + e.Message);
        }
    }
    void Delete()
    {
        if (product == null)
            return;
        if (db.Rows("SELECT 1 FROM sale_line WHERE product_id=? LIMIT 1",product.Id).Count > 0)
        {
            Ui.Notice("Товар входит в заказ. Удаление запрещено. Вернитесь в каталог или измените сведения о товаре.");
            return;
        }
        if (!Ui.Confirm($"Удалить товар «{product.Name}» ({product.Article}) и все его остатки?"))
            return;
        db.Execute("DELETE FROM product WHERE id=?",product.Id);
        CleanOldPhoto();
        DialogResult = true;
    }
}
