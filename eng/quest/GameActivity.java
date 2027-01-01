package org.llmgameengine.android;

import android.app.Activity;
import android.os.Bundle;
import android.util.Log;
import android.view.WindowManager;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.Executors;
import java.util.concurrent.ExecutorService;

/** Only the owner worker enters XR and libnode. Lifecycle notifications never join that worker. */
public final class GameActivity extends Activity {
    static final String TAG = "EngineQuest";
    private static final ExecutorService owner = Executors.newSingleThreadExecutor();
    private static volatile GameActivity current;
    private volatile boolean resumed, destroyed;
    private static native int runQuest(Activity activity, String root);
    private static native void lifecycle(int state);
    private static Class<?> graphicsClass() { return PlatformGraphics.class; }
    private static void error(ByteBuffer bytes) {
        Log.e(TAG, StandardCharsets.UTF_8.decode(bytes).toString());
    }
    static {
        System.loadLibrary("node");
        System.loadLibrary("openxr_loader");
        System.loadLibrary("engine");
    }

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        owner.execute(() -> {
            try {
                String root = new GameAssets(this).prepare();
                synchronized (GameActivity.class) {
                    if (destroyed) return;
                    current = this;
                    lifecycle(resumed ? 1 : 0);
                }
                if (runQuest(this, root) != 0) Log.e(TAG, "XR host exited with an error");
            } catch (Throwable t) {
                Log.e(TAG, "Unable to start XR", t);
            } finally {
                synchronized (GameActivity.class) { if (current == this) current = null; }
                if (!destroyed) runOnUiThread(this::finish);
            }
        });
    }
    private void change(int state) {
        synchronized (GameActivity.class) {
            resumed = state == 1;
            if (state == 2) destroyed = true;
            if (current == this) lifecycle(state);
        }
    }
    @Override protected void onResume() { super.onResume(); change(1); }
    @Override protected void onPause() { change(0); super.onPause(); }
    @Override protected void onDestroy() { change(2); super.onDestroy(); }
}
