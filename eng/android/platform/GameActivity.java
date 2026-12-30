package org.llmgameengine.android;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.pm.ApplicationInfo;
import android.graphics.Color;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioManager;
import android.os.Bundle;
import android.os.SystemClock;
import android.system.Os;
import android.system.OsConstants;
import android.util.Log;
import android.view.Choreographer;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.Surface;
import android.view.SurfaceHolder;
import android.view.SurfaceView;
import android.view.View;
import android.view.WindowManager;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;
import android.window.OnBackInvokedDispatcher;

import java.io.File;
import java.io.InputStream;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.Executor;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;

/** The UI owns every Surface. One long-lived worker owns every Node-API scope.
 * No call from that worker waits on the UI, including during surfaceDestroyed. */
public final class GameActivity extends Activity implements SurfaceHolder.Callback, Choreographer.FrameCallback {
    static final String TAG = "EngineGame";
    private static final Executor OWNER = Executors.newSingleThreadExecutor(job ->
            new Thread(null, job, "EngineOwner", 8 * 1024 * 1024L));
    private static final int START = 1, RESIZE = 2, TOUCH = 3, FRAME = 4, SUSPEND = 5,
            RESUME = 6, SOUND = 7, STOP = 8, CHECK = 9, DETACH = 10, ATTACH = 11;
    private static final int DEVICE_LOST = 2;
    private static native int dispatch(int op, Surface surface, String root, String storage, int a,
                                       int b, float x, float y, float z, long timeNs);
    private static volatile String detail;

    // Registered by the managed entry through bridge.c. Buffer lifetimes end on return.
    private static void error(ByteBuffer message) {
        detail = StandardCharsets.UTF_8.decode(message).toString();
        Log.e(TAG, detail);
    }
    private static Class<?> graphicsClass() { return PlatformGraphics.class; }

    private FrameLayout panel;
    private SurfaceView view;
    private TextView status;
    private AudioManager audio;
    private AudioFocusRequest focus;
    private boolean resumed, focused, active, soundAllowed, diagnostics, hasSurface;
    private int width, height;
    private long frameCount;
    private volatile boolean failed;
    private volatile int generation, live; // live is the attached generation, zero while detached
    private final AtomicBoolean pending = new AtomicBoolean();

    // OWNER only
    private boolean started, paused, checked, retried;
    private String root, storage, diagnosticMessage;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        diagnostics = EngineBuild.DIAGNOSTIC_HOST
                && (getApplicationInfo().flags & ApplicationInfo.FLAG_DEBUGGABLE) != 0
                && getIntent().getBooleanExtra("engineDiagnostics", false);
        Log.i(TAG, "startup API=" + android.os.Build.VERSION.SDK_INT
                + " pages=" + Os.sysconf(OsConstants._SC_PAGESIZE) + " diagnostics=" + diagnostics);
        panel = new FrameLayout(this);
        status = new TextView(this);
        status.setGravity(Gravity.CENTER);
        status.setTextSize(16);
        status.setPadding(24, 16, 24, 16);
        status.setTextColor(Color.WHITE);
        status.setBackgroundColor(0xdc15181d);
        status.setText("Loading…");
        panel.addView(status, new FrameLayout.LayoutParams(-1, -2, Gravity.CENTER));
        setContentView(panel);

        audio = getSystemService(AudioManager.class);
        focus = new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
                .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_GAME)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION).build())
                .setWillPauseWhenDucked(true)
                .setOnAudioFocusChangeListener(change -> setSound(active && change == AudioManager.AUDIOFOCUS_GAIN))
                .build();
        getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
                OnBackInvokedDispatcher.PRIORITY_DEFAULT, this::showMenu);

        OWNER.execute(() -> {
            try {
                System.loadLibrary("node");
                System.loadLibrary("engine");
                root = new GameAssets(this).prepare();
                String folder = diagnostics ? "js-storage-test" : "js-storage";
                storage = GameAssets.directory(new File(new File(getFilesDir(), folder), getPackageName()));
                runOnUiThread(() -> {
                    if (isDestroyed() || isFinishing()) return;
                    view = new SurfaceView(this);
                    view.getHolder().addCallback(this);
                    view.setOnTouchListener((v, event) -> touch(event));
                    panel.addView(view, 0, new FrameLayout.LayoutParams(-1, -1));
                });
            } catch (Throwable error) {
                fail(error);
            }
        });
    }

    @Override protected void onResume() {
        super.onResume();
        resumed = true;
        updateActive();
    }

    @Override protected void onPause() {
        resumed = false;
        updateActive();
        super.onPause();
    }

    @Override public void onWindowFocusChanged(boolean hasFocus) {
        super.onWindowFocusChanged(hasFocus);
        focused = hasFocus;
        updateActive();
    }

    private void updateActive() {
        boolean next = resumed && focused && hasSurface && !failed && width > 0 && height > 0;
        if (active == next) return;
        active = next;
        Log.i(TAG, (active ? "resume" : "pause") + " generation=" + generation);
        if (active) {
            soundAllowed = audio.requestAudioFocus(focus) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED;
            syncSurface();
            Choreographer.getInstance().postFrameCallback(this);
        } else {
            Choreographer.getInstance().removeFrameCallback(this);
            audio.abandonAudioFocusRequest(focus);
            soundAllowed = false;
            enqueue(() -> {
                if (started && !paused) {
                    suspend();
                }
            });
        }
    }

    private void setSound(boolean allowed) {
        if (allowed == soundAllowed) return;
        soundAllowed = allowed;
        enqueue(() -> {
            if (started && !paused) send(SOUND, allowed ? 1 : 0, 0, 0, 0, 0, 0);
        });
    }

    @Override public void surfaceCreated(SurfaceHolder holder) {
        hasSurface = true;
        generation++;
        Log.i(TAG, "surface create " + generation);
    }

    @Override public void surfaceChanged(SurfaceHolder holder, int format, int w, int h) {
        width = w;
        height = h;
        Log.i(TAG, "surface " + generation + " " + w + "x" + h);
        if (active && w > 0 && h > 0) syncSurface();
        else updateActive();
    }

    private void syncSurface() {
        Surface window = view.getHolder().getSurface();
        int w = width, h = height, stamp = generation;
        float scale = getResources().getDisplayMetrics().density;
        boolean allowed = soundAllowed;
        enqueue(() -> {
            boolean restarting = !started && retried;
            if (!started) {
                if (diagnostics && !checked) {
                    result(CHECK, dispatch(CHECK, null, root, storage, w, h, scale, allowed ? 1 : 0, 1, 0));
                    checked = true;
                }
                if (stamp != generation) return;
                detail = null;
                started = true;
                paused = true; // only STOP is valid if startup fails midway
                int code = dispatch(START, window, root, storage, w, h, scale,
                        allowed ? 1 : 0, diagnostics ? 1 : 0, 0);
                boolean unsupported = diagnostics && code == 1;
                if (!unsupported) result(START, code);
                diagnosticMessage = unsupported ? "Diagnostics only · " + detail : null;
                paused = false;
                frameCount = 0;
                Log.i(TAG, "started generation=" + stamp + " audio=" + allowed + " diagnosticOnly=" + unsupported);
            } else {
                if (live == 0) {
                    result(ATTACH, dispatch(ATTACH, window, null, null, w, h, scale, 0, 0, 0));
                    Log.i(TAG, "attached generation=" + stamp + " frames=" + frameCount);
                } else {
                    send(RESIZE, w, h, scale, 0, 0, 0);
                }
                if (paused) {
                    send(RESUME, 0, 0, 0, 0, 0, 0);
                    send(SOUND, allowed ? 1 : 0, 0, 0, 0, 0, 0);
                    paused = false;
                }
                if (live == stamp) return;
            }
            live = stamp;
            String message = diagnosticMessage;
            runOnUiThread(() -> {
                if (stamp != generation || failed) return;
                status.setVisibility(message == null ? View.GONE : View.VISIBLE);
                status.setText(message);
                if (restarting) Toast.makeText(this,
                        "Graphics device lost. The game restarted from saved data.", Toast.LENGTH_SHORT).show();
            });
        });
    }

    @Override public void surfaceDestroyed(SurfaceHolder holder) {
        retireSurface();
    }

    @Override protected void onDestroy() {
        if (view != null) {
            view.getHolder().removeCallback(this);
            retireSurface();
            // Closing the Activity also ends a game that was already detached in the background.
            OWNER.execute(() -> {
                try { stop(); }
                catch (Throwable error) { Log.e(TAG, "Release failed", error); }
            });
        }
        super.onDestroy();
    }

    private void retireSurface() {
        if (!hasSurface) return;
        hasSurface = false;
        width = height = 0;
        // Invalidate queued frames and touches. The owner covers any skipped pause below.
        updateActive();
        if (!failed) {
            status.setText("Resuming game…");
            status.setVisibility(View.VISIBLE);
        }
        int old = generation++;
        CountDownLatch released = new CountDownLatch(1);
        OWNER.execute(() -> {
            try {
                if (live != 0) {
                    if (!paused) suspend();
                    send(DETACH, 0, 0, 0, 0, 0, 0);
                    live = 0;
                    retried = false;
                }
            } catch (Throwable error) { handleFailure(error); }
            finally { released.countDown(); }
        });
        // Returning before the native owner releases this surface is unsafe.
        boolean interrupted = false;
        for (;;) {
            try { released.await(); break; }
            catch (InterruptedException error) { interrupted = true; }
        }
        if (interrupted) Thread.currentThread().interrupt();
        Log.i(TAG, "surface released " + old);
    }

    private void suspend() {
        send(TOUCH, -1, 3, 0, 0, 0, SystemClock.uptimeMillis() * 1000000L);
        if (diagnostics) Log.i(TAG, "pointer id=-1 action=3 source=pause");
        send(SOUND, 0, 0, 0, 0, 0, 0);
        send(SUSPEND, 0, 0, 0, 0, 0, 0);
        paused = true;
    }

    private void stop() {
        live = 0;
        if (!started) return;
        started = false;
        try {
            if (!paused) suspend();
        } finally {
            send(STOP, 0, 0, 0, 0, 0, 0);
        }
    }

    @Override public void doFrame(long timeNs) {
        if (!active || failed) return;
        Choreographer.getInstance().postFrameCallback(this);
        int stamp = generation;
        if (live != stamp || !pending.compareAndSet(false, true)) return;
        OWNER.execute(() -> {
            try {
                if (stamp == generation && started && !paused && !failed) {
                    send(FRAME, 0, 0, 0, 0, 0, timeNs);
                    frameCount++;
                    if (diagnostics && (frameCount == 1 || frameCount % 600 == 0))
                        Log.i(TAG, "frame=" + frameCount + " generation=" + stamp);
                }
            } catch (Throwable error) {
                handleFailure(error);
            } finally { pending.set(false); }
        });
    }

    private boolean touch(MotionEvent event) {
        if (!active || failed || live != generation) return true;
        int type = event.getActionMasked();
        if (type == MotionEvent.ACTION_CANCEL || (event.getFlags() & MotionEvent.FLAG_CANCELED) != 0) {
            queuePointer(event, -1, 3);
        } else if (type == MotionEvent.ACTION_MOVE) {
            for (int i = 0; i < event.getPointerCount(); ++i) queuePointer(event, i, 1);
        } else if (type == MotionEvent.ACTION_DOWN || type == MotionEvent.ACTION_POINTER_DOWN) {
            queuePointer(event, event.getActionIndex(), 0);
        } else if (type == MotionEvent.ACTION_UP || type == MotionEvent.ACTION_POINTER_UP) {
            queuePointer(event, event.getActionIndex(), 2);
        }
        return true;
    }

    private void queuePointer(MotionEvent event, int index, int action) {
        int id = index < 0 ? -1 : event.getPointerId(index);
        float x = index < 0 ? 0 : event.getX(index);
        float y = index < 0 ? 0 : event.getY(index);
        float pressure = index < 0 ? 0 : event.getPressure(index);
        long timeNs = event.getEventTime() * 1000000L;
        enqueue(() -> {
            if (started && !paused) {
                send(TOUCH, id, action, x, y, pressure, timeNs);
                if (diagnostics && action != 1) Log.i(TAG, "pointer id=" + id + " action=" + action);
            }
        });
    }

    private void enqueue(Runnable task) {
        int stamp = generation;
        OWNER.execute(() -> {
            if (failed || generation != stamp) return;
            try { task.run(); }
            catch (Throwable error) { handleFailure(error); }
        });
    }

    private static void send(int op, int a, int b, float x, float y, float z, long timeNs) {
        result(op, dispatch(op, null, null, null, a, b, x, y, z, timeNs));
    }

    private static void result(int op, int code) {
        if (code == DEVICE_LOST) {
            if (op == STOP) return;
            throw new DeviceLost("Android engine event " + op + " " + detail);
        }
        if (code != 0) throw new IllegalStateException("Android engine event " + op + " (" + code + ") " + detail);
    }

    private static final class DeviceLost extends RuntimeException {
        DeviceLost(String message) { super(message); }
    }

    private void handleFailure(Throwable error) {
        // One retry per surface. Don't loop if the replacement device fails too.
        if (error instanceof DeviceLost) paused = true; // Skip suspend/drain on a lost device.
        if (error instanceof DeviceLost && started && !retried) {
            retried = true;
            Log.w(TAG, "Graphics device lost", error);
            try { stop(); }
            catch (Throwable cleanup) { fail(cleanup); return; }
            runOnUiThread(() -> {
                if (active && !failed && live == 0) syncSurface();
            });
        } else {
            fail(error);
        }
    }

    private void fail(Throwable error) {
        if (failed) return;
        failed = true;
        Log.e(TAG, "Game stopped", error);
        try { stop(); }
        catch (Throwable cleanup) { Log.e(TAG, "Release failed", cleanup); }
        runOnUiThread(() -> {
            if (isDestroyed()) return;
            updateActive();
            LinearLayout group = new LinearLayout(this);
            group.setOrientation(LinearLayout.VERTICAL);
            TextView reason = new TextView(this);
            reason.setText("Could not start or continue the game.\n\n" + error);
            reason.setPadding(32, 32, 32, 32);
            ScrollView body = new ScrollView(this);
            body.addView(reason);
            group.addView(body, new LinearLayout.LayoutParams(-1, 0, 1));
            Button notices = new Button(this);
            notices.setText("Third-party notices");
            notices.setOnClickListener(v -> showNotices());
            group.addView(notices);
            setContentView(group);
        });
    }

    private void showMenu() {
        new AlertDialog.Builder(this).setTitle(getApplicationInfo().loadLabel(getPackageManager()))
                .setItems(new String[] {"Resume", "Third-party notices", "Close game"}, (dialog, item) -> {
                    if (item == 1) showNotices();
                    if (item == 2) finish();
                }).show();
    }

    private void showNotices() {
        try {
            String[] names = getAssets().list("notices");
            if (names == null || names.length == 0) throw new java.io.IOException("No packaged notices");
            Arrays.sort(names);
            new AlertDialog.Builder(this).setTitle("Third-party notices")
                    .setItems(names, (dialog, index) -> showNotice(names[index]))
                    .setNegativeButton("Close", null).show();
        } catch (Exception error) { showNoticeError(error); }
    }

    private void showNotice(String name) {
        try (InputStream file = getAssets().open("notices/" + name)) {
            TextView text = new TextView(this);
            text.setPadding(24, 16, 24, 16);
            text.setText(new String(file.readAllBytes(), StandardCharsets.UTF_8));
            text.setTextIsSelectable(true);
            ScrollView body = new ScrollView(this);
            body.addView(text);
            new AlertDialog.Builder(this).setTitle(name).setView(body).setNegativeButton("Close", null).show();
        } catch (Exception error) { showNoticeError(error); }
    }

    private void showNoticeError(Exception error) {
        new AlertDialog.Builder(this).setMessage(error.toString()).setNegativeButton("Close", null).show();
    }
}
