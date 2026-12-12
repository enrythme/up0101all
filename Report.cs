using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

namespace ShoeStore;

// The report captures the live visual tree after layout and the dispatcher have completed.
internal static class Report
{
    static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root,i);
            if (child is T match)
                yield return match;
            foreach (var nested in Children<T>(child))
                yield return nested;
        }
    }

    static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
    }

    static void Click(Window window,string label)
    {
        var button = Children<Button>(window).First(b=>Equals(b.Content,label));
        var peer = new ButtonAutomationPeer(button);
        ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
        Settle(window);
    }

    static byte[] Capture(Window window)
    {
        Settle(window);
        var view = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth),(int)Math.Ceiling(view.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var buffer = new MemoryStream();
        encoder.Save(buffer);
        return buffer.ToArray();
    }

    public static void Generate(Db db,ShopWindow main)
    {
        var pages = new List<(string,byte[])>();
        main.Show();
        pages.Add(("Вход в систему",Capture(main)));
        Click(main,"Войти как гость");
        pages.Add(("Каталог гостя",Capture(main)));
        Click(main,"Выйти");
        foreach (var (role,login,password) in new[]{
            ("Клиент","5d4zbu@tutanota.com","rwVDh9"),
            ("Менеджер","1diph5e@tutanota.com","8ntwUp"),
            ("Администратор","94d5ous@gmail.com","uzWC67")})
        {
            Children<TextBox>(main).Single().Text = login;
            Children<PasswordBox>(main).Single().Password = password;
            Click(main,"Войти");
            if (!main.Title.StartsWith("Каталог"))
                throw new InvalidOperationException("Не удалось открыть каталог.");
            pages.Add((role+" · каталог",Capture(main)));
            if (role == "Менеджер")
            {
                Children<TextBox>(main).First().Text = "ботинки Kari";
                pages.Add(("Поиск по наименованию и поставщику",Capture(main)));
            }
            if (role == "Администратор")
            {
                var product = Product.Load(db).First();
                var edit = new ProductWindow(db,product) {Owner=main};
                edit.Show();
                pages.Add(("Редактирование товара "+product.Article,Capture(edit)));
                edit.Close();
                var orders = new OrderWindow(db,true,db.Scalar("SELECT full_name FROM account WHERE login=?",login)) {Owner=main};
                orders.Show();
                pages.Add(("Список заказов",Capture(orders)));
                orders.Close();
            }
            Click(main,"Выйти");
        }
        var dir = Path.Combine(AppContext.BaseDirectory,"Documents");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir,"Проверка работы.docx");
        var temp = Path.Combine(dir,Guid.NewGuid()+".tmp");
        try
        {
            using (var zip = ZipFile.Open(temp,ZipArchiveMode.Create))
                WriteDocument(zip,pages);
            File.Move(temp,path,true);
        }
        finally
        {
            File.Delete(temp);
        }
        Ui.Notice("Скриншоты сохранены в "+path);
        main.Close();
    }

    static void WriteDocument(ZipArchive zip,List<(string Caption,byte[] Bytes)> pages)
    {
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        XNamespace a="http://schemas.openxmlformats.org/drawingml/2006/main";
        XNamespace pic="http://schemas.openxmlformats.org/drawingml/2006/picture";
        XNamespace r="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace rel="http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace ct="http://schemas.openxmlformats.org/package/2006/content-types";
        var body=new XElement(w+"body");
        var links=new XElement(rel+"Relationships");
        void Xml(string file,XElement xml)
        {
            using var stream=zip.CreateEntry(file).Open();
            xml.Save(stream);
        }
        XElement Link(string id,string type,string target)=>new(rel+"Relationship",new XAttribute("Id",id),new XAttribute("Type",r.NamespaceName+"/"+type),new XAttribute("Target",target));
        Xml("[Content_Types].xml",new XElement(ct+"Types",
            new XElement(ct+"Default",new XAttribute("Extension","rels"),new XAttribute("ContentType","application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(ct+"Default",new XAttribute("Extension","png"),new XAttribute("ContentType","image/png")),
            new XElement(ct+"Override",new XAttribute("PartName","/word/document.xml"),new XAttribute("ContentType","application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
        Xml("_rels/.rels",new XElement(rel+"Relationships",Link("main","officeDocument","word/document.xml")));
        for (int i=0;i<pages.Count;i++)
        {
            var (caption,bytes)=pages[i];
            var id="img"+i;
            var target="media/"+id+".png";
            using (var stream=zip.CreateEntry("word/"+target).Open())
                stream.Write(bytes);
            links.Add(Link(id,"image",target));
            var title=new XElement(w+"p",new XElement(w+"pPr",i==0?null:new XElement(w+"pageBreakBefore")),
                new XElement(w+"r",new XElement(w+"rPr",new XElement(w+"b"),new XElement(w+"sz",new XAttribute(w+"val","32"))),new XElement(w+"t",caption)));
            body.Add(title);
            using var input=new MemoryStream(bytes);
            var frame=BitmapFrame.Create(input);
            double scale=Math.Min(6200000.0/frame.PixelWidth,8100000.0/frame.PixelHeight);
            long cx=(long)(frame.PixelWidth*scale);
            long cy=(long)(frame.PixelHeight*scale);
            XElement Ext(XName name)=>new(name,new XAttribute("cx",cx),new XAttribute("cy",cy));
            var picture=new XElement(pic+"pic",
                new XElement(pic+"nvPicPr",new XElement(pic+"cNvPr",new XAttribute("id",0),new XAttribute("name",caption)),new XElement(pic+"cNvPicPr")),
                new XElement(pic+"blipFill",new XElement(a+"blip",new XAttribute(r+"embed",id)),new XElement(a+"stretch",new XElement(a+"fillRect"))),
                new XElement(pic+"spPr",new XElement(a+"xfrm",new XElement(a+"off",new XAttribute("x",0),new XAttribute("y",0)),Ext(a+"ext")),
                    new XElement(a+"prstGeom",new XAttribute("prst","rect"),new XElement(a+"avLst"))));
            body.Add(new XElement(w+"p",new XElement(w+"r",new XElement(w+"drawing",new XElement(wp+"inline",Ext(wp+"extent"),
                new XElement(wp+"docPr",new XAttribute("id",i+1),new XAttribute("name",caption)),
                new XElement(a+"graphic",new XElement(a+"graphicData",new XAttribute("uri",pic.NamespaceName),picture)))))));
        }
        body.Add(new XElement(w+"sectPr",new XElement(w+"pgSz",new XAttribute(w+"w",11906),new XAttribute(w+"h",16838)),
            new XElement(w+"pgMar",new XAttribute(w+"top",850),new XAttribute(w+"bottom",850),new XAttribute(w+"left",850),new XAttribute(w+"right",850))));
        Xml("word/document.xml",new XElement(w+"document",body));
        Xml("word/_rels/document.xml.rels",links);
    }
}
