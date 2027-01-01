# Kadr RAW 0.11.0 · Windows x64

**Made by photographers, for photographers.**

Kadr RAW is a free, open-source app for culling and editing photos. With a compatible FUJIFILM camera, you can compare film recipes on the same photo and develop a whole series of RAF files using the camera’s image processor.

[Project website](https://kn-develop.github.io/kadr-raw/en/) · [Compatibility](#compatibility) · [Latest release](https://github.com/KN-develop/kadr-raw/releases/latest) · [Questions and bug reports](https://github.com/KN-develop/kadr-raw/issues) · [Руководство на русском](README.md)

© 2026 Николай Иванов · [MIT License](LICENSE.txt)

Send suggestions, camera compatibility questions and bug reports to the developer at [n_13@bk.ru](mailto:n_13@bk.ru). For bug reports, please include the app version, camera model and steps to reproduce the issue.

## Compatibility

Without a camera, you can cull, copy, crop and save photos, correct perspective, manage local recipes and view saved previews. To generate a new camera preview or develop a full-resolution JPEG in **Develop**, connect a compatible FUJIFILM camera over USB.

**[Edit](#editing-without-a-camera) is hidden by default.** Choose **Settings → Enable experimental features**, click **Save**, then press **F4**. In this mode, you can adjust light and color without a camera and save a JPEG from a RAF’s embedded preview.

**Cull** and **Edit** open RAW files from FUJIFILM (RAF), Nikon (NEF), Canon (CR2 and CR3) and Sony (ARW, SR2, SRF), DNG files from cameras and smartphones, files with the `.raw` extension, JPEG (`.jpg`, `.jpeg`), PNG, BMP and TIFF (`.tif`, `.tiff`). **Develop** shows RAF, JPEG, PNG, BMP and TIFF files.

**Tested cameras:**

| Camera | Status | USB features |
| --- | --- | --- |
| FUJIFILM X-T30 II | ✅ Tested | Preview, RAF-to-JPEG development, reading and writing C1–C7 banks, reading all 98 WB pairs and writing 14 pairs to one bank |

Other FUJIFILM cameras may work, but compatibility is not guaranteed.

## Installation and launch

- **[Download the installer](https://github.com/KN-develop/kadr-raw/releases/latest/download/KadrRAW-Setup-x64.exe)**. Run `KadrRAW-Setup-x64.exe`. On a new installation, Setup recommends installing for all users in `%ProgramFiles%\Kadr RAW`. This requires administrator privileges. You can also install for your account only without administrator privileges. Setup creates a Start menu shortcut and offers to add a desktop shortcut.
- **[Download the portable ZIP](https://github.com/KN-develop/kadr-raw/releases/latest/download/KadrRAW-Windows-x64.zip)**. Extract `KadrRAW-Windows-x64.zip` to a writable folder such as `D:\app` and open **KadrRAW.exe**.

Both versions use .NET Framework 4.8 or later and the built-in Windows Portable Devices driver. You can run the app and work with photos offline without administrator privileges.

On a fresh installation, **Local recipes** is empty. To add a recipe, save your current settings or click **Import** and choose a file. The app never installs recipe collections or searches for X RAW Studio profiles automatically.

## Updating Kadr RAW

**If you use version 0.8.1 or earlier**, install the first update manually. Close Kadr RAW and download the [installer or ZIP](#installation-and-launch).

- **Installed app.** Run the new installer. Setup detects the previous installation mode and keeps your app folder and data. Click **Update** for a newer version or **Reinstall** for the same version. This installer blocks downgrades. To change installation modes, [transfer your data manually](#local-data).
- **Portable ZIP.** Extract the archive into the existing folder and replace `KadrRAW.exe`, `README.md`, `README.en.md` and `LICENSE.txt`. The `data` folder stays intact.

**Starting with version 0.8.2**, press **F1** and click **Check for updates**. Kadr RAW queries GitHub for the latest stable release. It never checks in the background.

If a newer version is available, Help shows the version number and a **Release notes** link. Finish editing the photo, copying files and using the camera, then click **Update**. Only then does the app download the appropriate installer or ZIP and compare its SHA-256 checksum with the one from GitHub. To cancel the download, close Help. After verification, Kadr RAW closes, installs the update, and restarts. Windows may ask for administrator permission for an all-users installation.

## Interface language

Click the gear in the upper-right corner. Under **Interface language**, select **English** or **Русский** and click **Save**. If the interface is in Russian, select **English** in the first drop-down and click **Сохранить**. The language changes immediately and persists after you restart the app. Wait for any USB operation to finish before switching languages.

New installations start in English on English-language Windows and in Russian otherwise. Transferring settings from the Russian-only version preserves the Russian interface. Switching languages preserves filenames and the names of folders, recipes and camera banks.

## License

Kadr RAW is distributed under the [MIT License](LICENSE.txt). You can use it free of charge for personal and commercial purposes. You may study and modify the code, build the app, and publish, distribute, or sell copies, including modified versions.

Include the copyright notice and license text in all copies or substantial portions of the software. The software is provided without warranty. These terms apply to the software and its documentation. Your photos and recipes remain yours.

The full license text is available in English in `LICENSE.txt` and under **F1 → MIT License**. This summary is for reference.

## Culling without a camera

**RAF integrity check.** When you open a folder containing RAF files, Kadr RAW offers to check them. Select **Don't ask again** and click **Yes** or **No** to remember your answer for future folders. Closing the prompt without answering leaves the setting unchanged. To change it, go to **Settings → Check RAFs when opening a folder**.

In **Cull**, click **Check file integrity** above the delete button to check every RAF in the current folder, including those hidden by filters. You can keep culling. Progress, a cancel button and the final counts appear below the filmstrip. Changing folders stops the check. The original files and color labels stay intact.

- **!** marks a potentially damaged RAF. Hover over the thumbnail or open the photo to see the reason. The embedded JPEG preview can look fine even when the sensor data is damaged.
- **?** means the file changed or could not be read. Reopen the folder and run the check again.

After the check, click **Damaged RAFs** under **Filters** to see only photos marked with **!**. When the left panel is collapsed, look for **! RAF** at the top. The filter excludes files marked with **?** and stays available after you dismiss the summary. You can combine it with color labels. Click the button again, choose another file type or switch to **Develop** to turn it off.

Kadr RAW checks the RAF header and section boundaries. For recognized uncompressed 12-bit and 14-bit layouts it also looks for empty sensor data, blocks filled with FF bytes, repeated blocks and shifted rows. The summary counts header-only checks separately for compressed or unfamiliar layouts. The check cannot detect every kind of damage. It applies only to RAF files.

The app first looks for an embedded JPEG preview, which requires no extra codecs. For NEF, CR2, CR3, ARW, SR2, SRF, DNG, and RAW files without a usable preview, the app tries a compatible RAW codec installed in Windows, such as Raw Image Extension. Several formats share the `.raw` extension. If neither a preview nor a compatible codec is available, the file stays in the filmstrip without an image. You can still select and label it.

1. In **Folders** on the left, click an arrow to expand a branch or click a folder name to view its photos. You can also press **Ctrl+O** or drag a folder or photo into the window. The tree shows the volume label next to each drive letter when available. Click the circular arrow to refresh the tree and volume labels.
2. Click a thumbnail or use the arrow keys. To select multiple files, click the boxes in the upper-left corners of the thumbnails. **Ctrl+click** adds or removes a single file, **Shift+click** selects a range, and **Ctrl+Shift+click** adds a range to the selection. In the filmstrip, check marks identify selected files and a bright border marks the current photo.
3. Under **Apply label** on the right, choose a color for the entire selection. **Ctrl+Z** restores all previous labels in one step. **Advance after labeling** moves to the next photo only when a single file is selected.
4. Press and release **Delete** or right-click a thumbnail and choose **Delete**. You can delete any photo in **Cull** and **Edit**. In **Develop**, you can delete only JPEGs. In **Cull**, you can also click **Move to Recycle Bin…** at the bottom right. Review the file list and confirm once for the entire group. Selecting **Don’t ask again** turns off confirmation in all modes. To bring back the prompt, click the gear in the upper-right corner, enable **Confirm before deleting photos**, and click **Save**.
5. To process a RAF in **Develop**, connect the same camera model that took the photo. Switching modes keeps only visible files selected. Label and type filters stay in place except for **Damaged RAFs**. The top bar shows the total number of selected files and how many are RAF files. In full screen, the selection count stays above the photo.

### Filters and paired photos

**Filters** is at the bottom of the left panel. Above it, **Cull** shows the folder tree and **Develop** and **Edit** show the histogram and shooting information. Click the arrow in the header to collapse the left panel. While the panel is collapsed, you can still access the filters at the top.

Drag the vertical dividers on either side of the photo to resize the left and right panels. Drag the horizontal divider above **Filters** to adjust the height of each section.

Drag the **top edge of the filmstrip** up to enlarge the thumbnails or down to fit more photos. All modes share the same filmstrip and panel sizes. The app remembers them between sessions. In a small window, the app temporarily limits their size to leave room for the photo.

In **Cull** and **Edit**, the **RAW** filter includes RAF, NEF, CR2, CR3, ARW, SR2, SRF, DNG, and RAW files. In **Develop**, this filter changes to **RAF**. The **JPEG** filter shows `.jpg` and `.jpeg` files. If the folder also contains PNG, BMP or TIFF files, the button reads **JPG+** and shows those formats alongside JPEGs. You can also select multiple colors and **Unlabeled**. Label counts reflect the selected file type, and file type counts reflect the selected labels. Only visible files stay selected after filtering. Click a filter again to clear it. Click **All** or open another folder to clear all filters.

A turquoise line connects adjacent thumbnails of a raw file and its JPEGs. For example, `DSCF3953.RAF`, `DSCF3953.JPG`, and `DSCF3953_1.jpg` form one group. The app also recognizes suffixes such as `_2`, `_3`, and so on. When you open a folder, exact filename matches take priority. If a filter hides a paired file, the chain icon remains visible. Hover over the icon to see the filenames. PNG, BMP and TIFF files with the same base name stay separate.

In **Cull**, enable **Label linked JPEGs** below the color labels to apply or clear a RAW file’s label on all its JPEGs, including those hidden by a filter. For example, labeling `DSCF3953.RAF` red also labels both JPEGs in the example red. Changing a JPEG’s label affects only that JPEG. **Ctrl+Z** restores each photo’s previous color. The app remembers this option, which is off by default.

### Copying files

1. In any mode, select photos and press **Ctrl+C**. You can also right-click the main photo or a selected thumbnail and choose **Copy files** to copy the whole selection. Choosing **Copy files** on an unselected thumbnail copies only that file. To copy a RAW and its companion JPEG, select both.
2. Open the destination folder and press **Ctrl+V**, click the paste button next to **Folder**, or right-click and choose **Paste files**. In an empty folder, right-click the center of the window. You can also copy files to and from Windows File Explorer.
3. Kadr RAW selects the new copies in the filmstrip. If a name is taken, the app adds `_1`, `_2` and so on. When you copy a RAW and JPEG with the same base name together, both get the same suffix. To interrupt a batch, click **Stop after this photo**. Hover over the summary in the status bar for details of any errors.

The Windows clipboard transfers only the original files in supported formats. To copy an edited photo, save the result first and select it in the filmstrip. Labels, edits, crops and perspective settings in Kadr RAW stay with the originals. The app skips folders and unsupported files. It cannot paste text or screenshots from the clipboard.

### Moving multiple files to the Recycle Bin

Pressing **Delete** or choosing **Delete** on a selected thumbnail acts on the selection. In **Develop**, only `.jpg` and `.jpeg` files in a mixed selection move to the Recycle Bin. The RAFs stay selected. Choosing **Delete** on a thumbnail outside the selection affects that file alone. **Label linked JPEGs** leaves your selection unchanged.

In **Develop**, deleting the open JPEG takes you back to its linked RAF with its edits. Kadr RAW clears only the filters that hide the RAF. If the JPEG has no linked RAF, the app selects a neighboring photo.

A progress bar and counter show how many files have been processed. Each thumbnail disappears as its file moves. You can switch to another app while the transfer runs. Click **Stop after this photo** or press **Esc** to stop after the current file. Files that could not be moved remain in the filmstrip. Hover over the message in the status bar for details.

### Restoring a deleted photo

After moving a file, the app tells you where it went. In the Windows Recycle Bin, select **Restore**. On a memory card or when the Windows Recycle Bin is unavailable, open the **Kadr RAW Trash** subfolder in the original photo folder and move the file back. The app adds a number if a filename is already in use. Photos in this subfolder still take up space on the drive or card. Reopen the original folder to see the restored photo in the filmstrip. **Ctrl+Z** cannot restore deleted files.

| Shortcut | Action |
| --- | --- |
| F2 / F3 | Cull / Develop |
| F4 | Open [Edit](#editing-without-a-camera) when experimental features are enabled |
| ← / →, Home / End | Go to the previous / next photo or the first / last photo |
| Shift + ← / →, Shift + Home / End | Extend or shrink the selected range |
| Ctrl+A / Ctrl+D | Select all visible files / clear the selection |
| Ctrl+C / Ctrl+V | Copy selected files / paste copies into the current folder |
| Ctrl+Shift+C / Ctrl+Shift+V in **Edit** | Copy the current photo’s adjustments / paste them onto the selected photos |
| Esc or click the selection count | Keep only the current photo selected. In full screen, Esc first returns to the normal window |
| 6, 7, 8, 9, 5 | Apply a red, yellow, green, blue, or purple label, respectively. These keys also work with Ctrl |
| 0 / Ctrl+Z | Remove the label / undo the last label change in **Cull** and **Develop** |
| Ctrl+Z / Ctrl+Y in **Edit** | Undo / redo an adjustment, including pasting edits or applying a preset to a group |
| Delete | Move selected files to the Recycle Bin in **Cull** and **Edit**, or only selected JPEGs in **Develop** |
| Mouse wheel over the filmstrip | Scroll thumbnails left or right without changing the current photo |
| Z or double-click | Toggle between Fit and 100%. Scroll over the main photo to zoom and drag to pan when zoomed in |
| F11 / Esc | Enter / exit full screen |
| Ctrl+S | Save the current photo with its applied edits. For a RAF in **Develop**, save a named recipe |
| Enter or Ctrl+E in **Develop** | Develop the selected RAF files and save JPEGs alongside the originals |
| Shift+Enter / hold Space in **Develop** | Generate a preview using the camera / compare with the embedded preview |
| Hold Space in **Edit** | Temporarily hide adjustments while keeping the crop and perspective |
| C / P | Open Crop / Perspective for the current photo in any mode |
| X / Alt+A / O | In Crop, swap width and height, lock the aspect ratio, or cycle through grids |
| Backspace / Delete in **Guided** mode | Remove the last guide |
| Enter / Esc in Crop and Perspective | Apply the crop and perspective / cancel changes |
| F1 | Help and update checks |

## Editing without a camera

**Edit** is experimental. By default, the tab is hidden and the **F4** shortcut is inactive.

1. Click the gear in the upper-right corner to open **Settings**.
2. Select **Enable experimental features** and click **Save**.
3. Select a photo in the filmstrip and press **F4** or click **Edit** next to **Develop**.

To hide the tab and disable its commands, clear the checkbox and click **Save**. If the editor is open, Kadr RAW switches to **Cull**. Your existing adjustments remain visible on the photos.

For RAF files, the editor uses the embedded JPEG preview. Its resolution may be lower than the sensor resolution. When you [develop a RAF with the camera](#raf-files-and-camera-development), Kadr RAW applies the same adjustments on your PC to the full-resolution JPEG returned by the camera.

Sliders affect only the current photo. To edit several photos at once, select them in the filmstrip and paste adjustments or apply a preset. You can mix any supported formats, such as RAF, NEF and JPEG. Kadr RAW saves edits on your PC separately from the originals and the camera development settings.

Switch tools using the icons along the right edge of the window. **A gold dot beside an icon** marks a tool with changes for the current photo. Click a section heading to collapse or expand it.

| Tool | How to use it |
| --- | --- |
| Light, color and effects | Adjust exposure, contrast, highlights, shadows, whites and blacks. Choose a white balance preset or use the eyedropper on a neutral gray area. Adjust vibrance, saturation, texture, clarity, haze, vignette and grain. |
| Crop and perspective | Press **C** for the crop or **P** for perspective. **Enter** applies the geometry and **Esc** cancels the current changes. |
| Curve | Choose RGB or an individual channel. Click the graph and drag a point. Enter precise input and output values if needed. Right-click an interior point to remove it. Expand **Parametric curve** to adjust four tonal ranges and the boundaries between them. |
| Color mixer | Choose one of eight colors or go to **Point color → Pick from photo**. Set the sample’s hue range, then adjust hue, saturation and luminance. |
| Color grading | Drag the point on the shadows, midtones or highlights wheel. The direction sets the hue and the distance from the center sets saturation. Adjust the selected range’s luminance, blending and balance below. Click **Global** to adjust hue, saturation and luminance across the entire photo. |
| Detail | Adjust sharpening, radius, detail, masking and luminance and color noise reduction. Check the result at 100% zoom. |
| Optics | Manually correct distortion and chromatic aberration and reduce purple and green fringing. |
| Blur | A radius of zero blurs the entire image. Increase the radius to keep the center sharp. |
| Calibration | Adjust the shadow tint and the hue and saturation of each of the three primary colors. |

Drag a slider or type a value and press **Enter**. Double-click a slider or its label to reset it. Hold the eye icon to temporarily disable a section. The reset button next to it restores the section’s defaults.

Hold **Before / after** or **Space** to compare the photo with and without adjustments. The crop and perspective stay in place. Press **Ctrl+S** to [save the result](#saving-your-edits) for the current photo.

While the same photo stays open, **Ctrl+Z** undoes the last adjustment and **Ctrl+Y** redoes it. You can undo a paste or a preset applied to a group in one step. Each photo gets its own previous settings back.

### Copying photo adjustments

1. Open the edited photo and click **Copy** or press **Ctrl+Shift+C**. Kadr RAW captures all adjustments at that point, including curves and zero values. Later changes to the source photo leave the copy intact.
2. Select the destination photos in the filmstrip. Use **Ctrl+click** for individual photos, **Shift+click** for a range or **Ctrl+A** for all visible photos.
3. Click **Paste** or press **Ctrl+Shift+V**. Kadr RAW replaces the full set of adjustments on each destination photo. It skips the source photo if it remains selected. Each photo keeps its own crop, perspective, label and camera development settings.

You can also right-click the main photo or a thumbnail to access these commands. **Ctrl+C** and **Ctrl+V** still [copy and paste files](#copying-files).

### Lightroom presets

1. In **Edit**, click **Presets** next to **Before / after**, then **Import**. Choose `.xmp` files, older `.lrtemplate` presets or `.zip` archives containing either or both formats. You can import the archives without unpacking them first. Kadr RAW saves the presets in the local library as XMP files. Importing leaves the current photo unchanged.
2. Select one or more photos and click a name under **My presets**. The preset applies immediately to **all selected photos**. Only settings included in the preset change. For example, if the preset sets saturation and omits exposure, each photo keeps its own exposure. An explicit zero replaces the previous setting. Crops and perspective stay in place.
3. To reuse your settings on other photos, enter a name and click **Save preset**. To share them with another application, click **Export**. Both commands save the full set of adjustments, including zero values. Exports always use `.xmp`. Older `.lrtemplate` files are supported for import only.

Supported settings include light, color, effects, the parametric curve, RGB and individual channel point curves, color mixing, color grading, detail, selected manual optics adjustments and calibration. **Results can differ from Lightroom.** Kadr RAW uses its own algorithms on the available image, including a RAW file’s embedded preview. It converts temperatures in kelvin approximately, relative to 5500 K. It simplifies dense curves to 16 points and skips masks, profiles and automatic adjustments. Hover over the preset name to see skipped fields.

If a name is taken in the library, Kadr RAW adds a number. The delete button removes the library copy after confirmation. The original preset file stays intact.

On export, Kadr RAW can replace an existing XMP file after confirmation if it recognizes the file as a Lightroom develop preset. The app protects photo sidecars, `.kadr.xmp` drafts and other XMP files from being overwritten. If a protected file already has that name, choose a new one.

Kadr RAW saves blur, point color and manual chromatic aberration adjustments in its own fields and restores them on reimport. When transferring a preset to Lightroom, rely on the shared settings only.

## Active adjustments

In **Develop**, each RAF file has its own settings. The first time you open a photo, Kadr RAW shows its embedded preview and reads the shooting settings from its metadata. Missing or unrecognized values default to **As shot**. Exposure compensation for development starts at 0 EV because the RAW file already reflects the exposure used when shooting.

**Active adjustments** shows the source of the photo’s settings. Each RAF can link to one source at a time, either a camera bank or a local recipe. You can also adjust the photo manually without linking it to either.

In **Develop**, select a RAF and add other photos using the thumbnail checkboxes or **Ctrl+click**. Use **Shift+click** for a range or **Ctrl+A** for all visible files. As long as the current RAF stays selected, it stays on screen without triggering another preview. If the selection includes any RAFs, the current photo is one of them.

**Adding photos to the selection does not copy adjustments.** Changes in **Active adjustments** apply to all selected RAFs. Kadr RAW skips other file types. Each photo keeps its own labels, crop, perspective and adjustments from **Edit**.

- **Choosing a recipe.** Choose a bank (C1–C7) under **Camera banks** or click a recipe in the **Local recipes** list. Each selected RAF gets an independent copy of the full settings, including all white balance shifts, and a link to the source. **Each photo keeps its own exposure compensation.**
- **Adjusting individual settings.** Each selected RAF gets the new value for just the setting you change. For example, setting exposure compensation to +2/3 EV gives them all +2/3 EV while preserving each photo’s sharpness and white balance.

To continue editing just the current RAF, press **Esc** or click the selection count. In full screen, the first press of **Esc** returns you to the normal window.

Kadr RAW saves edits on your PC and restores them when you return to the photo, even after restarting the app. Opening the recipe picker, filtering the list, reading camera banks over USB, and restoring saved edits never reapply a recipe automatically.

- **Camera bank.** Changing any setting except EV removes the bank link and highlight. Both return when the settings match the bank again.
- **Local recipe.** When the photo’s settings differ from the recipe, its name is highlighted and marked **modified**. The link stays in place. Changing only EV does not trigger this label.

Click **Restore settings from file** to clear adjustments for the current RAF only, including EV and its link to a source, even when several photos are selected. The app restores the original settings and embedded preview. The app saves geometry and adjustments from **Edit** separately. To return to the embedded preview while keeping your edits, click **Reset preview** above the photo. Both commands remove the full-resolution and fast previews for the current RAF from the cache. To compare temporarily with the original, hold **Space**.

To send settings from the open RAF directly to your camera, click **Write photo settings to camera…**. Check the filename, choose a bank (C1–C7), and click **Write to C… and verify**. The app sends supported settings from the file along with your edits. You can skip saving a recipe to the library.

### Copying settings between photos

1. In **Develop**, right-click a RAF thumbnail or the main photo and choose **Copy settings**. Kadr RAW remembers that photo’s adjustments, crop and perspective. You can copy a perspective correction even if the photo has no other edits.
2. Right-click another RAF thumbnail and choose **Paste settings…**. If the photo is selected, the app applies the settings to all selected RAFs. If it is outside the selection, only that photo receives the settings. Kadr RAW skips the source photo, JPEGs, and other file formats.
3. On the first paste, Kadr RAW selects all available **Adjustments** and keeps the section collapsed. Click the arrow beside the count to choose individual settings. For example, clear the exposure checkbox to keep each photo’s EV. **White balance** includes the mode, temperature and shifts.
4. **Crop** and **Perspective** work independently. **Crop** transfers the frame, rotation, straightening and flips. **Perspective** transfers the correction and guides using the orientation you see on screen for each destination photo. Select only **Perspective** to keep each photo’s crop. If you select only **Crop**, existing guides rotate and flip with each photo. Options missing from the source are disabled.
5. Click **Paste**. Kadr RAW remembers your choices across sessions. **Cancel** leaves the photos and your previous choices unchanged.

Pasting a complete recipe or bank retains its link even when you exclude exposure. For manual adjustments, Kadr RAW takes each destination RAF’s original settings into account. Kadr RAW keeps the copied settings separate from files on the Windows clipboard until you close the app. Labels, original files and adjustments from **Edit** stay intact.

## Crop

1. In **Cull** or **Edit**, open any supported photo and press **C**. In **Develop**, the same tools are available for RAF, JPEG, PNG, BMP and TIFF. The editor shows the entire image, including areas you cropped out earlier. For a RAF, you can set the crop before or after generating a camera preview.
2. The crop starts with the original aspect ratio locked. Click the lock or press **Alt+A** to unlock or lock the current ratio. You can also choose a preset or enter your own ratio. Click **⇄** or press **X** to switch the crop between portrait and landscape.
3. Drag the edges or corners of the crop box. Hold **Alt** to resize from the center. When the ratio is unlocked, hold **Shift** to keep the current ratio temporarily. Drag inside the box or use the arrow keys to move it. Hold **Shift** with the arrow keys to move in larger steps.
4. To rotate the photo, move outside the box and drag when the curved double-headed arrow appears. You can also use the slider or enter an angle from −45° to +45°. Click **Straighten along a line** and draw along the horizon or a vertical edge. You can also rotate in 90° steps, flip the image, and display grids. The output dimensions in pixels appear below the aspect ratio controls.
5. Click **Apply**, press **Enter**, or double-click inside the box. Click **Cancel** or press **Esc** to restore the previous crop. Apply changes before switching photos. To remove just the framing, rotation and flips, choose **Reset → Apply** on the **Crop** tab.

## Perspective

In any mode, select a photo and press **P**. For example, try **Vertical** to straighten the sides of a building that appear to converge at the top. Press **C** and **P** to switch between Crop and Perspective. Both tabs edit the current photo, even when you have several photos selected.

- **Auto** balances the horizon and perspective. **Level** straightens the horizon, **Vertical** straightens vertical lines, and **Full** aligns both axes. If the app cannot find enough distinct edges, it keeps the previous correction.
- **Guided** lets you draw two to four guides, up to two per axis. Start with two well-separated edges of a building. The app identifies the axis from the direction of each line. If needed, add horizontal guides along the roofline and the base. Drag the endpoints to adjust them using the magnifier. Right-click a line to remove it, or press **Backspace** or **Delete** to remove the last guide.
- **Manual adjustments** work on their own or alongside alignment. Adjust vertical and horizontal perspective, rotation up to ±10°, aspect, scale and X/Y offsets. **Projection** reduces stretching near the edges of wide-angle photos. Double-click a slider or its label to reset that value.
- **Constrain crop** is enabled by default and zooms in to fill the frame. Turn it off to leave empty areas white, including in the saved image. Select **Show original geometry** to compare the photo with and without perspective correction.

**Off** clears the alignment and guides while preserving manual adjustments. **Reset** on the **Perspective** tab also clears manual perspective adjustments and keeps the crop. Click **Apply** or press **Enter** to apply changes from both tabs, or click **Cancel** to discard them.

## Saving your edits

### JPEG, PNG, BMP and TIFF

Kadr RAW saves your adjustments automatically in a draft on your PC. For crop and perspective changes, click **Apply**. A pencil appears on the thumbnail in the filmstrip. The original file stays intact. You can switch photos or restart the app and return to the draft later. To discard the draft, click **Discard edits** next to the save button.

Click **Save** or press **Ctrl+S** and choose how to save the image.

- **Create a copy** saves the result alongside the original in the same format. For example, for `Photo.png`, the app suggests `Photo-1.png`, then `Photo-2.png` and so on. The copy becomes selected in the filmstrip. When you return to the original, you’ll see it without the edits.
- **Replace original** writes the result to the original path. **You cannot undo this in Kadr RAW.** Choose **Create a copy** to keep the original file.
- **Cancel** closes the dialog and keeps your draft.

The app re-encodes edited JPEGs at quality 97. PNG images retain transparency. For a multipage TIFF, the app opens and copies only the first page. Saving may discard some metadata. The copy contains one still image without layers, animation or embedded video. Color and tonal adjustments, effects, arbitrary rotations and perspective corrections produce 8-bit-per-channel images.

For read-only files, multipage TIFFs, CMYK images, animated PNGs and JPEGs with appended video, only **Create a copy** is available. The app also blocks replacement if it detects reduced bit depth or lost transparency. The image size limit is 160 megapixels.

### RAW files without a camera

In **Edit**, adjust the photo and click **Save JPEG…** or press **Ctrl+S**. This works with all supported RAW formats, including RAF. **Cull** also offers this option for NEF, CR2, CR3, ARW, SR2, SRF, DNG and `.raw`. The dialog shows the available image dimensions. Choose **Create a copy** to save a file such as `Photo-1.jpg` alongside the original. The app uses the embedded preview or the image supplied by a Windows codec. Its resolution may be lower than the sensor resolution. If the app cannot display the image, editing is unavailable. Kadr RAW never replaces RAW files.

Saving a copy from a RAF preview keeps the original RAF’s adjustments. For every format except RAF, Kadr RAW stores drafts in `data\image-edits`. Each draft is linked to the file’s full path, size and modification time. If you move, rename or modify the original, the app stops applying the previous edits. For these formats, saving the result successfully clears the draft.

### RAF files and camera development

In **Develop**, the camera preview shows the current RAF’s geometry and adjustments from **Edit**. For single and batch exports, Kadr RAW applies these settings on the PC to the full-resolution JPEG returned by the camera. It applies the geometry first, then the adjustments. If the edits change the image, the app re-encodes the JPEG at quality 97. Otherwise it saves the camera JPEG without re-encoding it.

Kadr RAW saves the crop, perspective settings, guides and adjustments from **Edit** in `data\crops\<key>.kadr.xmp`. The key depends on the full path to the RAF file. When transferring your work to another computer, copy the `data` folder and preserve the photos' full paths, including drive letters and filenames, and modification dates. Moving or renaming a RAF file breaks the link to its saved settings. The app reports a mismatch if the file size or modification date changes.

If there is no crop in `data\crops`, the app can read a sidecar from an earlier version, such as `DSCF0001.RAF.kadr.xmp` alongside the photo. **Reset → Apply** overrides that crop as well. The original sidecar and any Adobe sidecar such as `DSCF0001.xmp` stay untouched.

**Compatibility with earlier versions.** Adjustments from **Edit** use Kadr RAW XMP v3. Earlier versions cannot read these files. Without adjustments, the app saves perspective settings in XMP v2 (supported since 0.9.9) and ordinary crops in XMP v1.

## Local recipes

In **Develop**, open a RAF file and go to **Local recipes**. To search, enter words from a recipe’s path or name. Clicking a recipe in the list immediately applies it to all selected RAFs. To keep the current photo’s settings, click **Save as…** before choosing a different recipe.

Kadr RAW preselects the last local recipe you applied. It remembers this choice when you switch photos or restart the app, even if you rename or move the recipe. Click **Load** to apply it to the selected RAFs. The current photo keeps its own adjustments, and a check mark identifies its linked recipe in the list.

### Saving and updating recipes

1. Click **Save as…** or press **Ctrl+S**. If the photo is linked to a local recipe, the app fills in its name and folder path. For a linked camera bank, it fills in only the bank name.
2. Choose a name and folder. For example, `Portraits / Studio` creates a nested folder. Leave the folder field blank to save at the top level. Change the name or folder to save a separate version. To update an existing recipe, keep its name and folder and confirm the replacement.
3. Saving links the current RAF to the new or updated local recipe. A new recipe does not store the photo’s exposure compensation. Updating a recipe preserves the recipe’s own EV value.

Updating a recipe on one photo leaves the adjustments on other photos intact. When you return to another linked RAF, the app restores its own settings. If any setting except EV differs from the updated recipe, its name is marked **modified**.

Choosing **••• → Rename or move…** keeps linked photos connected to the recipe. Recipes in different folders can share a name. Empty folders disappear automatically. Deleting a recipe removes the link while preserving photo settings and previously exported files.

### Import, export, and PC copies

- Click **Import** and select one or more `.kadr` or `.fp1` files. If a recipe with the same name already exists in the same folder, the new copy gets a number. The original files and your current settings stay unchanged.
- To share a saved recipe, choose **••• → Export selected recipe to .kadr**. To save the current photo’s settings, choose **Export settings to .kadr**. The default destination is `data\exports`. You can choose a different folder. The file includes the path within the library and all 14 white balance (WB) shift pairs.
- **Local recipes → ••• → PC copies…** opens copies of C1–C7 from a previous version or a WB sync. This option appears when at least one copy exists. You can apply a copy to the selected RAFs or export it to `.kadr`. Editing the photo or running a quick USB check leaves these copies intact. Click **Save as…** to add your version to the library.

### Upgrading an existing library

If your recipes are still inside `data\workspace.json`, the first time the app opens that file it creates a backup named `workspace.v1.json` and moves the recipe library to `presets.json`. If it finds a complete, unmodified collection bundled with an earlier release, it asks once whether to keep that collection. Click **No** to keep only your own recipes. All other entries and local copies of C1–C7 are preserved either way. If the old collection is incomplete or has been edited, the app keeps the entire library to preserve your changes.

## One recipe, a separate shift for each WB mode

The app stores 14 red/blue (R/B) shift pairs for each RAF and each recipe, with values from −9 to +9. **As shot** uses the value from the RAF file and keeps the stored pairs intact. Custom 1–3 select the corresponding modes on the camera. Recipe files do not transfer custom WB reference measurements between camera bodies.

Open a RAF file and set Auto to R +4, B −5. Then set Daylight to R −2, B +6. Switch back to Auto and you'll see +4 and −5 again. Click **All WB modes** to see a table of all pairs. In color temperature mode, the app also saves the Kelvin value separately.

- Clicking a local recipe applies all of its R/B pairs to each selected RAF. Further edits to the photos leave the saved recipe unchanged.
- **••• → Use only WB from the selected recipe** copies the active mode, its shift, and the temperature for Kelvin mode to the selected RAFs. You can combine different versions of a recipe this way and then save the result.
- **••• → Read current WB from camera via USB** reads the R/B pair and mode from the bank currently accessible over USB. In Kelvin mode, it also reads the temperature. The app shows the source bank number and values before copying them. Each selected RAF keeps its other 13 pairs. The app sends no commands to switch or write camera banks.

FP1 stores one active shift pair. On import, the remaining pairs start at zero. DR Auto uses the value from the photo. The app disables D Range Priority and uses manual highlight and shadow settings, so a profile that had D Range Priority enabled may look different. Import supports the development settings available in the editor. Rotation and output format settings from FP1 are ignored.

## Camera banks and local copies

The first time you open **Develop**, the app requests the C1–C7 names and settings from the connected camera. Click **Check USB** or **↻** to refresh the list. This quick read retrieves only the active R/B pair for each bank and leaves the photo’s adjustments unchanged.

Select one or more RAFs and choose a bank under **Camera banks**. Kadr RAW copies the bank’s settings into **Active adjustments** for each selected RAF, including **all 14 R/B pairs**, the Kelvin temperature and the active WB mode. Each photo keeps its own exposure compensation. You can apply the bank directly without creating a local copy or running WB sync.

The first time you select a bank after connecting the camera, Kadr RAW temporarily switches WB modes in that bank to read all 14 pairs, then restores and verifies the original mode. **Keep the camera on and the USB cable connected until the read finishes.**

Kadr RAW remembers each bank’s matrix separately. While the camera stays connected, switching photos or returning to a bank that has already been read skips the full scan. **Check USB** and **↻** keep the matrices for banks whose quick settings still match. After a verified single-pair write, the app updates that pair in the cached matrix.

After you reconnect the camera or restart the app, selecting a bank triggers a fresh scan. **Read and compare** always reads current values. Checks before and after writing to the camera still run for previously scanned banks.

Kadr RAW saves the full set of shifts for use on other photos, even with the camera disconnected. If the full set is missing and the camera is unavailable, the photo’s adjustments stay unchanged. Connect the camera, click **↻** and select the bank.

If you applied a bank in version 0.9.5, select it again to copy all 14 pairs. Save any manual edits you want to keep as a local recipe first.

### Writing to the camera

1. To send the current RAF’s settings, click **Write photo settings to camera…**. To send a saved recipe, select it under **Local recipes** and click **Write to camera…**.
2. Kadr RAW reads the camera banks over USB if needed. Check the filename or recipe name in the heading and select a destination bank (C1–C7). For a photo, the app suggests keeping the bank’s name. For a recipe, it suggests the recipe name if the camera supports it. You can enter up to 25 printable ASCII characters.
3. By default, the camera receives the active WB mode and one R/B pair, plus the temperature in Kelvin mode. The other shifts on the camera stay intact. To transfer all shifts along with the bank name and other settings, select **All 14 WB pairs and temperature** and click **Read and compare**. This option uses the experimental feature described below.
4. Click **Write to C… and verify** to confirm. Before writing, the app backs up the available settings in `data\backups`. With the default option, the backup includes only the active WB pair. If the camera bank has changed since the last read, the app cancels the write. After writing, it reads the settings back, checks them, and tries to restore changed fields if an error occurs.

The app skips “As shot” values, RAW development exposure compensation, JPEG format, and lens correction when writing to a shooting bank. Setting the dynamic range (DR) or tones manually disables D Range Priority.

### Syncing all 14 WB pairs

**Testing on a FUJIFILM X-T30 II confirmed that the app can read all 98 pairs and write all 14 pairs to one bank.** After a power cycle, C2 retained 14 distinct shifts, the selected WB mode and a temperature of 5600 K. After restoring C2, all 98 pairs and the other settings read from C1–C7 matched the backups. Writing all seven banks in a single batch has only been tested on a simulator.

Even a comparison temporarily switches WB modes and then restores the original mode. Keep the camera on and the USB cable connected until the operation finishes. If the connection drops, check the settings on the camera.

Sync transfers only white balance between a camera bank and the local copy with the same number. For example, C2 on the PC maps to C2 on the camera regardless of the bank names. You can transfer 14 pairs for one bank or all 98 pairs for C1–C7. Bank names, film simulations, the current photo’s settings, and saved recipes stay intact.

1. After checking USB, click **Sync white balance…** in **Camera banks**. Select one bank or all of C1–C7.
2. Click **Read and compare**. For each selected bank, compare the 14 R/B pairs, Kelvin temperature, and active mode on the PC and camera.
3. Choose one direction and confirm the transfer.
   - **Camera → PC** creates a local copy of the bank if needed. For an existing copy, it updates only the 14 pairs, temperature, and active mode.
   - **PC → camera…** transfers those values to the camera. The button is available when every selected bank has a local copy and there are differences to write.

With either method of writing all pairs to the camera, **As shot** keeps the camera bank's original WB mode. The app still writes all 14 pairs and the Kelvin temperature. Check pairs set to zero, especially after an FP1 import or when using settings from version 0.9.5.

To edit a few pairs, open a RAF file, select the bank under **Camera banks** and make your edits. Choose **Write photo settings to camera… → All 14 WB pairs and temperature**. This also sends the photo’s other settings to the camera, so review them before confirming.

Before transferring the settings, the app saves a `.kadr` file in `data\backups` for each destination bank. A filename containing `PC` identifies the previous local copy. A filename containing `USB` identifies the original camera settings with all 14 pairs. Bank backups cannot replace a full camera backup.

Before writing each bank, the app checks it against the values in the comparison window. After writing, it reads back and verifies all 14 pairs. A C1–C7 transfer includes a final check of all seven banks. If you stop the write or an error occurs, the app attempts to restore the banks it has written. Changes made on the camera since verification can prevent recovery. Check your backups if the app cannot confirm a full rollback.

## Preview and exposure

Select a RAF file in **Develop**. Under **Film and exposure**, adjust exposure compensation in 1/3 EV steps from −2 to +3 EV. Examples include −2/3, +1/3, and +1 2/3 EV. Previously saved values remain compatible.

- Click **Preview** or press **Shift+Enter** to request a new preview of the current RAF from the camera, even if a matching preview is already cached. The new result replaces the saved preview for the selected mode.
- When you switch camera banks, choose a different local recipe or adjust individual settings, the last preview of that RAF stays on screen until the camera returns a new one. If the request fails, the previous preview stays visible. With **Auto preview** off, press **Shift+Enter** to see the new settings.
- **Fast preview** below the photo in **Develop** works for both manual and automatic previews. It’s off by default, so the camera sends a full-resolution Fine JPEG. With **Fast preview** on, a FUJIFILM X-T30 II sends a 3120 × 2080 JPEG instead of 6240 × 4160 pixels. Kadr RAW remembers your choice after a restart. If **Auto preview** is on and a preview is already visible, toggling **Fast preview** refreshes it at the selected size.
- Hold **Space** to see the embedded RAF preview at the same zoom level and position. If a new automatic preview arrives while you hold Space, the app keeps it in memory. Release Space to see the latest available result.
- The **Histogram** on the left shows the RGB distribution of the visible image and updates as you compare versions. In any mode, hover over the photo to see a white dot on the histogram. It shows the brightness of the pixel under the pointer, with darker pixels on the left and brighter ones on the right. Below the histogram are the original photo's focal length, aperture, shutter speed, ISO, camera, lens, dimensions, and date. Click the arrow next to the heading to collapse or expand the panel. The app remembers its state.
- **Auto preview** is off by default. Select the checkbox above the preview button to have the camera update the preview when you edit a photo or choose a recipe. When you edit a group, the camera generates a preview only for the current RAF. Other photos in the group open with your edits already applied. When you return to an edited RAF, the app requests a new preview only if the cache has no match. Edits made within 350 ms are combined into one request. You can keep editing while the camera processes the photo. The app discards outdated results.
- Click **Reset preview** above the photo to remove both cached previews for the current RAF and return to the embedded preview while keeping your settings. Resetting the preview or switching photos prevents a pending result from appearing. Any USB transfer already in progress finishes normally. Turning off **Auto preview** stops automatic updates and leaves the last displayed result on screen.

### Preview cache

When you return to a RAF in **Develop**, Kadr RAW checks the source file, the development settings including EV, and the **Fast preview** setting. If they all match, the saved preview appears without another camera request. This works even after a restart, with **Auto preview** off or with the camera disconnected. If there is no match and **Auto preview** is off, the app shows the embedded RAF preview.

For each RAF, Kadr RAW keeps the latest full-resolution preview and the latest fast preview separately in `data\preview-cache`. It keeps the camera JPEGs and applies the current geometry and adjustments on screen. The cache is for viewing only. Export in **Develop** always uses the camera to develop the RAF again.

In **Cull** and **Develop**, RAF thumbnails share this cache. If there is no preview matching the settings and quality, the filmstrip uses the embedded preview. **Edit** always uses the embedded RAF preview. In all modes, the thumbnails reflect the current geometry and adjustments. Scrolling the filmstrip never triggers USB development.

Click the gear icon in the upper-right corner. Under **Preview cache**, set **Disk space limit** to 1, 2, 5, 10 or 20 GB and click **Save**. The default is **2 GB**. When the cache exceeds its limit, Kadr RAW removes the least recently used previews first.

**Cached JPEGs contain your photos and their EXIF metadata.** To remove all cached previews, wait for any USB transfer to finish, click **Clear cache…** in the same settings section and confirm. The current preview stays on screen. Your originals, photo adjustments, crops, perspective settings and exported JPEGs stay intact.

## Developing photos over USB

1. Close X RAW Studio and any other apps using the camera. Charge the battery. Select **USB RAW CONV./BACKUP RESTORE** in the camera’s connection settings, connect a USB data cable, and turn on the camera.
2. Click **Check USB**. If a compatibility warning appears, choose **Continue** or **Cancel**. After cancelling, click **Check USB** to try again. The app checks the camera mode and tries to read the banks. Even if the check succeeds, the camera may reject a particular RAF file or combination of settings.
3. Select a RAF file shot with the same camera model. If needed, click **Preview** or enable **Auto preview**. Generating a preview leaves the photo folder and the camera's shooting banks untouched.
4. Click **Save JPEG alongside RAF** or press Enter to save a JPEG in the original folder. Your current photo, preview, and selection stay in place. Select the new JPEG in the filmstrip to view it. Click **Back to RAF** to resume editing the original. If a JPEG with that name already exists, the app adds `_1`, then `_2`, and so on. Click **…** next to the main button to choose another folder.
5. Click **Develop selected RAFs** or press **Enter** to process just the selected RAFs. The app skips other file types. Before starting, check the RAF count and destination folder. Your selection and current photo stay in place after batch development.
6. **Filtered** processes every RAF file in the current filmstrip, including files outside the selection. With no filters active, this includes all RAF files in the open folder. Both commands use **each RAF’s own development settings, exposure compensation, geometry and adjustments from Edit**. For RAFs without adjustments, Kadr RAW uses the original settings from each file. Filters stay in place. Click **All** if the filters hide the new JPEGs.
7. To interrupt a batch, click **Stop after this photo**. Keep the camera on and the cable connected during transfers.

For export, the app always requests a full-resolution Fine JPEG at size L (3:2) in sRGB, even with **Fast preview** on. Output dimensions depend on the camera model and crop. HDR is unsupported. If you select a higher DR than the original allows, the app uses the maximum available for that photo and displays a notice. The recipe stays unchanged. An error stops the batch. If USB communication fails, check the connection mode, cable, camera model, RAF compatibility, and other apps using the camera. For troubleshooting, save the error message, including the command or field number.

For each request, the app sends the original RAF file to the camera, reads the profile, applies the changes, and checks the response before starting development. It sends only the active R/B pair. Development leaves the camera's C1–C7 shooting banks intact. The app checks the list of camera objects before and after development. Once it has saved and verified the result locally, it removes only the temporary JPEG created for that request. The app never substitutes the embedded preview for the developed image.

## Local data

Press **F1** and look for **Data folder** to see the current path.

- The **all-users installation** stores each user’s data in `%LOCALAPPDATA%\KadrRaw\data`.
- The **per-user installation** and the **portable ZIP** keep `data` next to `KadrRAW.exe`.

**Changing installation modes.** Close Kadr RAW. Run `KadrRAW-Setup-x64.exe /ALLUSERS` (all users) or `KadrRAW-Setup-x64.exe /CURRENTUSER` (your account only) and install in a separate folder. Before first launch, copy the existing `data` folder to its new location. For example, when switching from a per-user installation to all users, copy `data` from the app folder into `%LOCALAPPDATA%\KadrRaw\`. Check that `workspace.json` is directly inside `%LOCALAPPDATA%\KadrRaw\data`. If the new folder already contains data, back it up separately first. The app does not merge profiles automatically.

Files and folders appear in `data` as you use the app.

- `workspace.json` stores the interface language, the last settings read from the camera banks, local copies of C1–C7, the last folder and photo, culling and preview settings, and panel sizes and states. It also tracks the size and position of the main window and whether it was maximized.
- `presets.json` stores your recipe library and folder structure. The app creates this file when you save or import recipes or migrate an existing library. Browsing photos and changing panel settings leave it untouched.
- `photo-presets` holds [editing presets](#lightroom-presets) as XMP files, separate from the camera recipe library.
- `workspace.json.bak` and `presets.json.bak` hold the previous saved versions of the corresponding files.
- `labels` stores color labels by folder path and filename. Original photo metadata stays unchanged. Labels do not automatically follow files when you move or rename them.
- `edits` stores the adjustments for each edited RAF file, including EV and any link to a source. The app restores them when the full path, file size, and modification date match.
- `crops` holds the crop, perspective settings, guides and adjustments from **Edit** for each RAF.
- `image-edits` holds geometry and adjustment drafts for other formats until you save or discard them.
- `backups` holds camera bank backups. The default folder for exporting recipes is `exports`.
- `proof` holds temporary preview JPEGs. The app deletes these temporary files after reading them.
- `preview-cache` stores [saved previews](#preview-cache) and their EXIF metadata between sessions. Exported JPEGs go in a separate location alongside the RAF files or in the folder you choose.

**Backups.** Close the app and copy `data` to a safe place. To share the app, distribute the installer or ZIP. Your working folder contains personal data.

## Uninstalling

Close Kadr RAW. In Windows Settings, find **Kadr RAW** in the list of installed apps and click **Uninstall**. Uninstalling the all-users version preserves each user’s `data` folder.

If you installed for your account only, you can select the data to remove. Both boxes are unchecked by default.

- **Delete application settings** removes `data\workspace.json` and `workspace.json.bak`, including the last settings read from the camera banks and local copies of C1–C7.
- **Delete saved recipes (presets)** removes `data\presets.json` and `presets.json.bak`. Selecting it warns you that deletion cannot be undone. Choose **No, keep recipes** or close the warning to uncheck the box. Even after **Yes, delete**, the files stay in place until you confirm the uninstall.

Photos, labels, editing presets in `photo-presets`, individual RAF edits, drafts for other photos, crops, perspective settings, exported recipes, camera bank backups, and older archives such as `workspace.v1.json` are always kept. You can remove the portable ZIP version manually and keep its `data` folder.

## Building and testing

Extract `KadrRAW-Source.zip` and open PowerShell in the project folder. Building requires Windows x64 and .NET Framework 4.8 with its built-in Framework64 compiler, csc.exe. WPF tests require an interactive desktop.

Only `-Installer` requires [Inno Setup](https://jrsoftware.org/inno-setup/downloads) 7 (tested with 7.1.1) or 6.6 and later. If the script cannot find the compiler, add `-IsccPath 'D:\Tools\Inno Setup 7\ISCC.exe'` with your own path.

| Command | Result |
| --- | --- |
| `.\build.ps1` | Builds `build\KadrRAW.exe` |
| `.\build.ps1 -Test` | Builds the app and runs the tests |
| `.\build.ps1 -Test -Package` | Creates `dist\KadrRAW-Windows-x64.zip` and `dist\KadrRAW-Source.zip` after the tests pass |
| `.\build.ps1 -Installer` | Creates `dist\KadrRAW-Setup-x64.exe` |
| `.\build.ps1 -Install -InstallDir 'D:\app'` | Copies the four portable release files to the specified folder |
| `.\build.ps1 -Test -Package -Installer -Install` | Runs the tests, creates both archives and the installer, then updates the portable copy in `..\app` |

Close the copy you are updating before using `-Install`. This switch copies files without running Setup or registering the app with Windows. It preserves `data` and defaults to `..\app` next to the repository. Launching from `build` uses a separate `build\data` folder.

### Repository layout

- `src/Shell.cs` and `src/Shell.xaml` define the main window and its layout. `src/UI` contains the panels, dialogs, culling tools, and development controls. The English translation is in `src/Languages/en.json`.
- `src/Camera` handles USB communication, camera banks, and development. `src/Photos` handles photo loading, integrity checks, file copying, saving, metadata, and the Recycle Bin. `src/Crop` handles cropping and perspective correction.
- `src/Recipes` contains the data models and FP1 importer. `src/Storage/Store.cs` defines the data path and handles saving settings.
- `tests` groups tests by feature. `installer/KadrRAW.iss` is the installer script. `build` holds the compiled app, test executable, and screenshots. `dist` holds the release archives and installer.

Tests cover an empty library, manual import, saving, search, migration from the old format, and restarting the app, among other scenarios. Test photos and USB responses are synthetic. The transport test lists devices without sending commands to the camera.

### Testing WB sync on a camera

Before writing to all seven banks, test one bank whose settings you can change.

1. Open **Sync white balance… → Read and compare**. Take screenshots of the original values in the test bank and its neighbors. Check that the active modes remain unchanged after the read.
2. Select **Camera → PC** for the test bank. Run the comparison again and check all 14 pairs, the temperature, and the active mode. If the values match, there is no need to write them back.
3. If you are testing a write with different values, select **PC → camera…** for the test bank alone. Check its number before confirming. Wait for verification to finish and check that `data\backups` contains the original bank settings. Turn the camera off and back on. Click **Check USB** and run **Read and compare** again. Verify all 14 pairs, the temperature, and the active mode. Check that neighboring banks remain unchanged. Stop if you find any differences from the expected values.

## Technical references

- [ExifTool, FujiFilm tags](https://exiftool.sourceforge.net/TagNames/FujiFilm.html)
- [Adobe, cropping and rotating images in Camera Raw](https://helpx.adobe.com/camera-raw/desktop/edit-and-enhance-images/crop-rotate-and-geometry/rotate-crop-retouch-images-camera.html)
- [Microsoft, reading PTP device properties with WPD](https://learn.microsoft.com/en-us/windows/win32/wpd_sdk/issuing-the-getdevicepropvalue-command)
- [The RAF format in libopenraw](https://libopenraw.pages.freedesktop.org/formats/raf/)
- [Research on the FUJIFILM RAW conversion protocol](https://github.com/zgrimz/fujifilm-ptp-reference/blob/main/docs/05-raw-conversion.md)
- [D185 profile structure](https://github.com/zgrimz/fujifilm-ptp-reference/blob/main/docs/06-conversion-profile.md) and [parameter codes](https://github.com/zgrimz/fujifilm-ptp-reference/blob/main/docs/03-encodings.md)

Kadr RAW is independent of FUJIFILM. USB features may vary by camera model and firmware version.
