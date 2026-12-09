using Foundation;
using UIKit;

namespace K7Mix.Ios;

public sealed class TapeListController : UITableViewController
{
    private List<FileInfo> _tapes = [];

    public TapeListController() : base(UITableViewStyle.Plain) { }

    public override void ViewDidLoad()
    {
        base.ViewDidLoad();
        Title = "K7 Mix";
        NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Add, (_, _) => Import());
        TableView.RegisterClassForCellReuse(typeof(UITableViewCell), "tape");
        RefreshControl = new UIRefreshControl();
        RefreshControl.ValueChanged += (_, _) => { Reload(); RefreshControl.EndRefreshing(); };
        Reload();
    }

    public override void ViewWillAppear(bool animated)
    {
        base.ViewWillAppear(animated);
        Reload();
    }

    public void Reload()
    {
        if (!IsViewLoaded) return;
        _tapes = Library.Tapes();
        TableView.ReloadData();
    }

    private void Import()
    {
        var picker = new UIDocumentPickerViewController(["public.data"], UIDocumentPickerMode.Import)
        {
            AllowsMultipleSelection = true,
        };
        picker.DidPickDocumentAtUrls += (_, e) =>
        {
            foreach (var url in e.Urls)
            {
                try { Library.Add(url); } catch (Exception ex) { Fail(ex.Message); }
            }
            Reload();
        };
        PresentViewController(picker, true, null);
    }

    private void Fail(string message)
    {
        var alert = UIAlertController.Create("K7 Mix", message, UIAlertControllerStyle.Alert);
        alert.AddAction(UIAlertAction.Create("OK", UIAlertActionStyle.Default, null));
        PresentViewController(alert, true, null);
    }

    public override nint RowsInSection(UITableView tableView, nint section) => _tapes.Count;

    public override UITableViewCell GetCell(UITableView tableView, NSIndexPath indexPath)
    {
        var cell = tableView.DequeueReusableCell("tape", indexPath);
        var tape = _tapes[indexPath.Row];
        var config = cell.DefaultContentConfiguration;
        config.Text = Path.GetFileNameWithoutExtension(tape.Name);
        config.SecondaryText = $"{tape.Length / 1_048_576.0:0.#} MB";
        cell.ContentConfiguration = config;
        cell.Accessory = UITableViewCellAccessory.DisclosureIndicator;
        return cell;
    }

    public override void RowSelected(UITableView tableView, NSIndexPath indexPath)
    {
        tableView.DeselectRow(indexPath, true);
        NavigationController?.PushViewController(new PlayerController(_tapes[indexPath.Row].FullName), true);
    }

    public override void CommitEditingStyle(UITableView tableView, UITableViewCellEditingStyle editingStyle, NSIndexPath indexPath)
    {
        if (editingStyle != UITableViewCellEditingStyle.Delete) return;
        try { _tapes[indexPath.Row].Delete(); } catch (Exception ex) { Fail(ex.Message); return; }
        _tapes.RemoveAt(indexPath.Row);
        tableView.DeleteRows([indexPath], UITableViewRowAnimation.Automatic);
    }
}
