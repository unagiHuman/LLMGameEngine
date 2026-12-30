package org.llmgameengine.android;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Rect;
import android.graphics.Typeface;

import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.nio.IntBuffer;
import java.nio.charset.StandardCharsets;
import java.util.Locale;

/** Synchronous JNI calls. Each buffer is borrowed only until this method returns. */
final class PlatformGraphics {
    // canvas2d.js resolves its generic CSS names to these reference families.
    // Android uses its own glyphs and metrics; it does not package desktop fonts.
    private static Typeface face(String family) {
        switch (family.toLowerCase(Locale.ROOT)) {
            case "ms gothic": case "consolas": case "menlo": case "monospace":
            case "courier new": return Typeface.MONOSPACE;
            case "times new roman": case "noto serif jp": case "serif": return Typeface.SERIF;
            case "arial": case "roboto": case "yu gothic ui": case "segoe ui":
            case "noto sans jp": case "noto sans": case "sans-serif": return Typeface.SANS_SERIF;
            default: return null;
        }
    }

    // See JsFontOutlines.cs. Use a fixed em size for the metrics and all paths
    // in a face. Android does not expose DirectWrite design-unit glyph IDs.
    static byte[] outlines(String family, int weight, int style, String text) {
        Typeface face = face(family);
        if (face == null) return "missing".getBytes(StandardCharsets.UTF_8);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.SUBPIXEL_TEXT_FLAG);
        p.setTypeface(Typeface.create(face, Math.min(1000, Math.max(1, weight)), style != 0));
        p.setTextSize(1024);
        if (text == null) {
            Paint.FontMetricsInt f = p.getFontMetricsInt();
            Rect bounds = new Rect();
            p.getTextBounds("H", 0, 1, bounds);
            int cap = -bounds.top;
            p.getTextBounds("x", 0, 1, bounds);
            return ("found|1024|" + -f.ascent + "|" + f.descent + "|" + f.leading + "|" + cap + "|"
                    + -bounds.top + "|" + -f.ascent + "|" + -f.descent + "|" + f.leading)
                    .getBytes(StandardCharsets.UTF_8);
        }
        StringBuilder glyphs = new StringBuilder();
        Path path = new Path();
        for (int i = 0; i < text.length();) {
            int code = text.codePointAt(i), next = i + Character.charCount(code);
            String glyph = text.substring(i, next);
            boolean present = p.hasGlyph(glyph);
            if (i > 0) glyphs.append('\n');
            glyphs.append(present ? code + 1 : 0).append(' ').append(p.measureText(glyph));
            i = next;
            if (!present) continue;
            path.rewind();
            p.getTextPath(glyph, 0, glyph.length(), 0, 0, path);
            if (path.isEmpty()) continue;
            float[] points = path.approximate(0.5f);
            for (int k = 0; k < points.length; k += 3) {
                // An unchanged arc length marks the move to a new contour.
                if (k == 0) glyphs.append(" M ");
                else if (points[k] == points[k - 3]) glyphs.append(" Z M ");
                else glyphs.append(" L ");
                glyphs.append(points[k + 1]).append(' ').append(points[k + 2]);
            }
            glyphs.append(" Z");
        }
        return glyphs.toString().getBytes(StandardCharsets.UTF_8);
    }

    static void text(String text, float pixels, int weight, float spacing, ByteBuffer metrics,
                     ByteBuffer advances, ByteBuffer rgba, int width, int height, int padding) {
        Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.SUBPIXEL_TEXT_FLAG);
        paint.setTypeface(Typeface.create(Typeface.DEFAULT, Math.max(1, Math.min(weight, 1000)), false));
        paint.setTextSize(pixels);
        paint.setLetterSpacing(spacing / pixels);
        paint.setColor(Color.WHITE);
        Paint.FontMetricsInt line = paint.getFontMetricsInt();
        if (metrics != null) {
            metrics.order(ByteOrder.nativeOrder()).asFloatBuffer().put(paint.measureText(text))
                    .put(-line.ascent).put(line.descent).put(line.leading);
        }
        if (advances != null && !text.isEmpty()) {
            float[] widths = new float[text.length()];
            paint.getTextWidths(text, widths);
            FloatBuffer edges = advances.order(ByteOrder.nativeOrder()).asFloatBuffer();
            float x = 0;
            for (float next : widths) edges.put(x += next);
        }
        if (rgba == null) return;
        Bitmap bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888);
        try {
            Canvas canvas = new Canvas(bitmap);
            canvas.drawText(text, padding, padding - line.ascent, paint);
            copyPixels(bitmap, rgba, true);
        } finally {
            bitmap.recycle();
        }
    }

    /** The first call reads only dimensions. The caller validates that extent
     * with the renderer's budget before making a second call with pixel storage. */
    static long image(ByteBuffer source, ByteBuffer rgba) {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inScaled = false;
        options.inJustDecodeBounds = true;
        BitmapFactory.decodeStream(new Bytes(source.duplicate()), null, options);
        int w = options.outWidth, h = options.outHeight;
        if (w <= 0 || h <= 0) return 0;
        if (rgba != null) {
            if ((long) w * h > rgba.remaining() / 4) return 0;
            options.inJustDecodeBounds = false;
            options.inPremultiplied = false;
            options.inPreferredConfig = Bitmap.Config.ARGB_8888;
            Bitmap image = BitmapFactory.decodeStream(new Bytes(source), null, options);
            if (image == null) return 0;
            try {
                if (image.getWidth() != w || image.getHeight() != h) return 0;
                copyPixels(image, rgba, false);
            } finally {
                image.recycle();
            }
        }
        return ((long) w << 32) | h;
    }

    private static void copyPixels(Bitmap bitmap, ByteBuffer target, boolean mask) {
        int w = bitmap.getWidth(), h = bitmap.getHeight();
        IntBuffer out = target.order(ByteOrder.LITTLE_ENDIAN).asIntBuffer();
        int rows = Math.min(h, 32);
        int[] pixels = new int[Math.multiplyExact(w, rows)];
        for (int y = 0; y < h; y += rows) {
            int n = Math.min(h - y, rows);
            bitmap.getPixels(pixels, 0, w, 0, y, w, n);
            for (int i = 0; i < n * w; ++i) {
                // getPixels gives straight-alpha ARGB; the engine takes straight RGBA bytes.
                int p = pixels[i];
                pixels[i] = mask ? p | 0x00ffffff
                        : (p & 0xff00ff00) | ((p >>> 16) & 255) | ((p & 255) << 16);
            }
            out.put(pixels, 0, n * w);
        }
    }

    private static final class Bytes extends InputStream {
        private final ByteBuffer bytes;
        Bytes(ByteBuffer bytes) { this.bytes = bytes; }
        @Override public int read() { return bytes.hasRemaining() ? bytes.get() & 255 : -1; }
        @Override public int read(byte[] dst, int offset, int length) {
            if (length == 0) return 0;
            if (!bytes.hasRemaining()) return -1;
            int n = Math.min(length, bytes.remaining());
            bytes.get(dst, offset, n);
            return n;
        }
    }
}
