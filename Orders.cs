using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ShoeStore;

internal sealed class OrderWindow : Window
{
    readonly Db db;
    readonly bool admin;
    readonly DataGrid grid = new() { IsReadOnly = true, AutoGenerateColumns = false, CanUserAddRows = false, SelectionMode=DataGridSelectionMode.Single };
    public OrderWindow(Db db,bool admin,string person)
    {
        this.db = db;
        this.admin = admin;
        Ui.Setup(this,"Заказы",1120,630);
        var root = new DockPanel { Margin = new Thickness(10) };
        var user = Ui.Text(person);
        user.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(user,Dock.Top);
        root.Children.Add(user);
        var buttons = new WrapPanel { Background = Ui.Secondary };
        buttons.Children.Add(Ui.Button("Назад",Close));
        if (admin)
        {
            buttons.Children.Add(Ui.Button("Добавить заказ",()=>Edit(null),true));
            buttons.Children.Add(Ui.Button("Редактировать",()=>Edit(Selected())));
            buttons.Children.Add(Ui.Button("Удалить заказ",Delete));
        }
        DockPanel.SetDock(buttons,Dock.Top);
        root.Children.Add(buttons);
        string[] labels = {"Номер","Создан","Доставка","Пункт выдачи","Получатель","Код","Статус","Состав (артикул × количество)"};
        for (int i=0;i<labels.Length;i++)
            grid.Columns.Add(new DataGridTextColumn { Header = labels[i], Binding = new Binding($"[{i}]") });
        root.Children.Add(grid);
        Content = root;
        Refresh();
    }
    void Refresh() => grid.ItemsSource = db.Rows("""
        SELECT s.id,s.ordered_on,s.delivery_on,p.name,a.full_name,s.pickup_code,t.name,
          (SELECT group_concat(pr.article||' × '||l.quantity,', ') FROM sale_line l JOIN product pr ON pr.id=l.product_id WHERE l.sale_id=s.id)
        FROM sale s JOIN pickup p ON p.id=s.pickup_id JOIN account a ON a.id=s.account_id JOIN status t ON t.id=s.status_id ORDER BY s.id
        """);
    string Selected() => (grid.SelectedItem as string[])?[0] ?? throw new ArgumentException("Выберите строку заказа.");
    void Edit(string? id)
    {
        if (admin && new OrderEditor(db,id) {Owner=this}.ShowDialog()==true)
            Refresh();
    }
    void Delete()
    {
        var id = Selected();
        if (admin && Ui.Confirm($"Безвозвратно удалить заказ № {id} вместе с его позициями?"))
        {
            db.Execute("DELETE FROM sale WHERE id=?",id);
            Refresh();
        }
    }
}

internal sealed class OrderEditor : Window
{
    readonly Db db;
    readonly string? id;
    readonly TextBox created = new(), delivery = new(), code = new(), lines = new() {AcceptsReturn=true,MinHeight=80};
    readonly ComboBox pickup, account, status;
    public OrderEditor(Db db,string? id)
    {
        this.db = db;
        this.id = id;
        Ui.Setup(this,id == null ? "Добавление заказа" : "Редактирование заказа",660,720);
        var form = new StackPanel { Margin=new Thickness(18) };
        string[] data = id == null ? new[]{DateTime.Today.ToString("yyyy-MM-dd"),DateTime.Today.ToString("yyyy-MM-dd"),"","","",""} :
            db.Rows("SELECT ordered_on,delivery_on,pickup_id,account_id,pickup_code,status_id FROM sale WHERE id=?",id)[0];
        created.Text=data[0];
        delivery.Text=data[1];
        code.Text=data[4];
        Ui.Field(form,"Дата заказа (ГГГГ-ММ-ДД)",created);
        Ui.Field(form,"Дата доставки (ГГГГ-ММ-ДД)",delivery);
        pickup=Lookup(form,"Пункт выдачи","SELECT id,name FROM pickup ORDER BY id",data[2]);
        account=Lookup(form,"Получатель","SELECT id,full_name||' • '||login FROM account ORDER BY full_name",data[3]);
        Ui.Field(form,"Код получения",code);
        status=Lookup(form,"Статус","SELECT id,name FROM status ORDER BY name",data[5]);
        if (id!=null)
            lines.Text=string.Join(Environment.NewLine,db.Rows("SELECT p.article,l.quantity FROM sale_line l JOIN product p ON l.product_id=p.id WHERE sale_id=? ORDER BY p.id",id).Select(x=>string.Join(" ",x)));
        Ui.Field(form,"Состав заказа (артикул и количество, по одному товару на строку)",lines);
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Button("Назад",Close));
        buttons.Children.Add(Ui.Button("Сохранить",Save,true));
        form.Children.Add(buttons);
        Content=new ScrollViewer {Content=form};
    }
    ComboBox Lookup(Panel form,string title,string query,string selected)
    {
        var box = new ComboBox { ItemsSource=db.Rows(query).Select(r=>new KeyValuePair<string,string>(r[0],r[1])).ToList(),
            SelectedValuePath="Key", DisplayMemberPath="Value" };
        box.SelectedValue=selected;
        if (box.SelectedIndex<0)
            box.SelectedIndex=0;
        Ui.Field(form,title,box);
        return box;
    }
    void Save()
    {
        if (!DateOnly.TryParseExact(created.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)
            || !DateOnly.TryParseExact(delivery.Text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end) || start>end)
            throw new ArgumentException("Введите существующие даты в формате ГГГГ-ММ-ДД. Доставка должна быть в день заказа или позднее.");
        if (string.IsNullOrWhiteSpace(code.Text))
            throw new ArgumentException("Укажите код получения.");
        var items=new Dictionary<string,int>();
        foreach (var line in lines.Text.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            var parts=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length!=2 || !int.TryParse(parts[1],out var count) || count<1)
                throw new ArgumentException("Укажите артикул и положительное целое количество для каждой позиции.");
            var rows=db.Rows("SELECT id FROM product WHERE article=?",parts[0]);
            if (rows.Count==0 || !items.TryAdd(rows[0][0],count))
                throw new ArgumentException("Проверьте артикул "+parts[0]+". Товар должен быть в каталоге и встречаться в заказе один раз.");
        }
        if (items.Count==0)
            throw new ArgumentException("Добавьте хотя бы одну позицию заказа.");
        db.InTransaction(() =>
        {
            var key=id ?? db.Scalar("SELECT coalesce(max(id),0)+1 FROM sale");
            db.Execute("""
                INSERT INTO sale VALUES(?,?,?,?,?,?,?) ON CONFLICT(id) DO UPDATE SET
                ordered_on=excluded.ordered_on,delivery_on=excluded.delivery_on,pickup_id=excluded.pickup_id,
                account_id=excluded.account_id,pickup_code=excluded.pickup_code,status_id=excluded.status_id
                """,key,created.Text,delivery.Text,pickup.SelectedValue,account.SelectedValue,code.Text.Trim(),status.SelectedValue);
            db.Execute("DELETE FROM sale_line WHERE sale_id=?",key);
            foreach (var item in items)
                db.Execute("INSERT INTO sale_line VALUES(?,?,?)",key,item.Key,item.Value);
        });
        DialogResult=true;
    }
}
