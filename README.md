# Disk Rewind

Where did my disk space go? Disk Rewind highlights what grew on your Windows drive.
Scan today, then scan again. The disk says it had a byte to eat.

![Disk Rewind showing a sample free-space drop, the files that grew, and the Move to Recycle Bin button](docs/disk-rewind-v0.2.1.jpg)

## Run

With the .NET 8 SDK on Windows, run this from the project directory.

```powershell
dotnet run -c Release
```

Choose a **Drive**, then click **Scan now** to save a baseline. Scan again after a download, update, or other disk activity. Double-click a result to reveal it in Explorer. Closing the window leaves Disk Rewind in the tray, where it scans the selected drive hourly. Use **Exit** from the tray menu to quit.

Disk Rewind starts on the Windows system drive and can scan other local NTFS drives. Each drive keeps its own two latest snapshots. The Files tab shows the largest individual increases. The Folders tab groups net changes by each file's direct parent folder. Scan history stays in `%LOCALAPPDATA%\DiskRewind`.

The free-space chart keeps up to 48 recent scans per drive. Click a point to see which files and folders grew between that scan and the previous one. Use the left and right arrow keys to move between scans when the chart has focus.

Select a file or folder in the latest scan and choose **Move to Recycle Bin**. Check the full path in the confirmation. Moving a folder includes everything inside it. Space stays in use while the item is in the Recycle Bin.

The scanner reads allocated sizes and file IDs in batches from directory handles. It counts hard links once and skips reparse points. Drive free space also includes allocations outside the scanner's coverage, so the report shows the difference as **Unattributed**.

## License

Disk Rewind is free for personal and other noncommercial use under the [PolyForm Noncommercial License 1.0.0](LICENSE). Contributions are welcome. Contact [silveryverse](https://github.com/silveryverse) for a separate commercial license.

## Support Disk Rewind

If Disk Rewind helped you find your missing disk space, you can [buy me a coffee](https://buymeacoffee.com/silveryverse). Thanks for trying it!
