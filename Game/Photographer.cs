using Dalamud.Interface.Textures;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Utility;

namespace GlamourSnapshot;

/// <summary>Saves a cropped picture of the player as they appear on your screen, used as the preview.</summary>
public sealed class Photographer(Database database, string folder)
{
    public string PathOf(string file) => Path.Combine(folder, file);

    public void Take(int snapshotId, ulong gameObjectId)
        // Wait a moment so the right-click menu has closed before the frame is grabbed.
        => _ = Plugin.Framework.RunOnTick(() => Grab(snapshotId, gameObjectId), delayTicks: 20);

    private async Task Grab(int snapshotId, ulong gameObjectId)
    {
        try
        {
            if (Plugin.Objects.SearchById(gameObjectId) is not IPlayerCharacter player || !TryFrame(player, out var uv0, out var uv1))
            {
                Plugin.Chat.Print("[Glamour Snapshot] Saved without a photo: keep the player on screen to get one.");
                return;
            }

            // A new name every time, so a retaken photo is not hidden by the texture cache.
            var file = await SaveCrop(uv0, uv1, snapshotId.ToString());

            var old = database.All().FirstOrDefault(s => s.Id == snapshotId);
            if (old == null)
            {
                File.Delete(PathOf(file)); // entry was deleted while we were working
                return;
            }

            database.SetPhoto(snapshotId, file);
            Delete(old.PhotoFile);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Could not take a preview photo");
        }
    }

    private async Task<string> SaveCrop(Vector2 uv0, Vector2 uv1, string prefix)
    {
        var args = new ImGuiViewportTextureArgs
        {
            ViewportId = ImGuiHelpers.MainViewport.ID,
            TakeBeforeImGuiRender = true, // leaves plugin windows out of the picture
            KeepTransparency = false,
            Uv0 = uv0,
            Uv1 = uv1,
        };
        using var texture = await Plugin.Textures.CreateFromImGuiViewportAsync(args);

        var png = Plugin.Readback.GetSupportedImageEncoderInfos()
            .First(c => c.Extensions.Contains(".png", StringComparer.OrdinalIgnoreCase));
        var file = $"{prefix}-{DateTime.UtcNow.Ticks}.png";
        Directory.CreateDirectory(folder);
        await Plugin.Readback.SaveToFileAsync(texture, png.ContainerGuid, PathOf(file), leaveWrapOpen: true);
        return file;
    }

    /// <summary>Opens the folder holding the picture, with the file selected where the system allows it.</summary>
    public void Reveal(string file)
    {
        var path = PathOf(file);
        try
        {
            if (File.Exists(path))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else
                Dalamud.Utility.Util.OpenLink(folder);
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "Could not open the photo folder");
            try
            {
                Dalamud.Utility.Util.OpenLink(folder);
            }
            catch (Exception)
            {
                // nothing more to try
            }
        }
    }

    public void Delete(string file)
    {
        if (file.Length == 0)
            return;
        try
        {
            File.Delete(PathOf(file));
        }
        catch (IOException e)
        {
            Plugin.Log.Warning(e, "Could not delete {File}", file);
        }
    }

    private static bool TryFrame(IPlayerCharacter player, out Vector2 uv0, out Vector2 uv1)
    {
        uv0 = uv1 = default;
        var viewport = ImGuiHelpers.MainViewport;
        var feet = player.Position;
        var head = feet + new Vector3(0, 2.1f, 0);
        if (!Plugin.GameGui.WorldToScreen(feet, out var bottom, out var feetVisible) |
            !Plugin.GameGui.WorldToScreen(head, out var top, out var headVisible))
            return false;
        if (!feetVisible && !headVisible)
            return false;

        var height = MathF.Max(MathF.Abs(bottom.Y - top.Y) * 1.3f, viewport.Size.Y * 0.2f);
        var size = new Vector2(height * 0.7f, height);
        var centre = (top + bottom) / 2 - viewport.Pos;

        uv0 = Vector2.Clamp((centre - size / 2) / viewport.Size, Vector2.Zero, Vector2.One);
        uv1 = Vector2.Clamp((centre + size / 2) / viewport.Size, Vector2.Zero, Vector2.One);
        return uv1.X - uv0.X > 0.02f && uv1.Y - uv0.Y > 0.05f;
    }
}
