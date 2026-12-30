package org.llmgameengine.android;

import android.content.Context;
import android.content.res.AssetManager;

import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.security.MessageDigest;
import java.util.HashSet;
import java.util.Locale;
import java.util.Set;
import java.util.regex.Pattern;

import org.json.JSONArray;
import org.json.JSONObject;

/** Only the Node and renderer data need real paths. The DEX, libraries, notices
 * and game manifest remain in the signed APK. localStorage lives outside here. */
final class GameAssets {
    private static final Pattern HASH = Pattern.compile("[a-fA-F0-9]{64}");
    private final File base;
    private final AssetManager assets;
    private final MessageDigest sha;
    private final byte[] buffer = new byte[65536];
    private final JSONArray files;
    private final String version;
    private long total;

    GameAssets(Context context) throws Exception {
        base = new File(context.getNoBackupFilesDir(), "engine-assets");
        assets = context.getAssets();
        sha = MessageDigest.getInstance("SHA-256");
        byte[] manifest;
        try (InputStream stream = assets.open("game-files.json")) {
            manifest = stream.readAllBytes();
        }
        version = hex(sha.digest(manifest));
        files = new JSONArray(new String(manifest, StandardCharsets.UTF_8));
        Set<String> names = new HashSet<>();
        for (int i = 0; i < files.length(); ++i) {
            JSONObject item = files.getJSONObject(i);
            String path = item.getString("path");
            long bytes = item.getLong("bytes");
            if (bytes < 0 || !HASH.matcher(item.getString("sha256")).matches() ||
                    !names.add(path.toLowerCase(Locale.ROOT)) || path.indexOf('\\') >= 0 ||
                    path.indexOf(':') >= 0 || path.chars().anyMatch(Character::isISOControl)) {
                throw new IOException("ANDROID_ASSETS_INVALID: " + path);
            }
            for (String part : path.split("/", -1)) {
                if (part.isEmpty() || part.equals(".") || part.equals("..")) {
                    throw new IOException("ANDROID_ASSETS_INVALID: " + path);
                }
            }
            total = Math.addExact(total, bytes);
        }
        if (files.length() == 0) throw new IOException("ANDROID_ASSETS_EMPTY");
    }

    /** Called on the single game thread, before it opens any game files. */
    String prepare() throws Exception {
        directory(base);
        File current = new File(base, version);
        File pending = new File(base, "pending");
        removeTree(pending);
        boolean reused = current.isDirectory() && !Files.isSymbolicLink(current.toPath())
                && fileCount(current) == files.length() && transfer(current, false);
        if (!reused) {
            // Keep the preceding version and user data intact if a write or check fails.
            if (base.getUsableSpace() < total) throw new IOException("ANDROID_SPACE_REQUIRED: " + total);
            directory(pending);
            try {
                if (!transfer(pending, true)) throw new IOException("ANDROID_ASSET_HASH");
                removeTree(current);
                if (!pending.renameTo(current)) throw new IOException("ANDROID_ASSET_RENAME");
            } finally {
                removeTree(pending);
            }
        }
        File[] retired = base.listFiles();
        if (retired != null) for (File child : retired) {
            if (!child.equals(current) && HASH.matcher(child.getName()).matches()) removeTree(child);
        }
        android.util.Log.i(GameActivity.TAG, "assets " + (reused ? "verified" : "installed")
                + " files=" + files.length() + " bytes=" + total + " version=" + version);
        return current.getAbsolutePath();
    }

    private boolean transfer(File folder, boolean install) throws Exception {
        File root = folder.getCanonicalFile();
        for (int i = 0; i < files.length(); ++i) {
            JSONObject item = files.getJSONObject(i);
            String path = item.getString("path");
            File target = new File(root, path);
            if (!target.getAbsolutePath().equals(target.getCanonicalPath())) {
                throw new IOException("ANDROID_ASSETS_PATH: " + path);
            }
            long expected = item.getLong("bytes");
            if (!install && (!target.isFile() || target.length() != expected)) return false;
            if (install) directory(target.getParentFile());
            sha.reset();
            long size = 0;
            try (InputStream in = install ? assets.open("game/" + path, AssetManager.ACCESS_STREAMING)
                                          : new FileInputStream(target);
                 FileOutputStream out = install ? new FileOutputStream(target) : null) {
                int n;
                while ((n = in.read(buffer)) != -1) {
                    size = Math.addExact(size, n);
                    if (size > expected) return false;
                    sha.update(buffer, 0, n);
                    if (out != null) out.write(buffer, 0, n);
                }
            }
            if (size != expected || !hex(sha.digest()).equalsIgnoreCase(item.getString("sha256"))) {
                if (install) throw new IOException("ANDROID_ASSET_HASH: " + path);
                return false;
            }
        }
        return true;
    }

    // Refuse a cached directory with an extra module or a symlink.
    private static int fileCount(File folder) {
        File[] children = folder.listFiles();
        if (children == null) return -1;
        int count = 0;
        for (File child : children) {
            if (Files.isSymbolicLink(child.toPath())) return -1;
            int files = child.isDirectory() ? fileCount(child) : 1;
            if (files < 0) return -1;
            count += files;
        }
        return count;
    }

    static String directory(File dir) throws IOException {
        if ((!dir.isDirectory() && !dir.mkdirs()) || Files.isSymbolicLink(dir.toPath())) {
            throw new IOException("ANDROID_DIRECTORY: " + dir.getName());
        }
        return dir.getAbsolutePath();
    }

    private static void removeTree(File entry) throws IOException {
        if (!Files.isSymbolicLink(entry.toPath()) && entry.isDirectory()) {
            File[] files = entry.listFiles();
            if (files == null) throw new IOException("ANDROID_ASSET_LIST");
            for (File child : files) removeTree(child);
        }
        Files.deleteIfExists(entry.toPath());
    }

    private static String hex(byte[] digest) {
        StringBuilder result = new StringBuilder(64);
        for (byte b : digest) result.append(Character.forDigit((b & 255) >>> 4, 16))
                                   .append(Character.forDigit(b & 15, 16));
        return result.toString();
    }
}
