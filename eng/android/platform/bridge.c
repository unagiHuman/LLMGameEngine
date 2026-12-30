// Compiled into libengine.so. No global JNIEnv or retained Java Activity.
// JNI calls never let exceptions escape through NativeAOT.
#if defined(ENGINE_ANDROID_DIAGNOSTICS) && !defined(_GNU_SOURCE)
#define _GNU_SOURCE 1 // pipe2
#endif
#include <aaudio/AAudio.h>
#include <android/log.h>
#include <android/native_window_jni.h>
#include <jni.h>
#include <limits.h>
#include <signal.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#ifdef ENGINE_ANDROID_DIAGNOSTICS
#include <errno.h>
#include <fcntl.h>
#include <pthread.h>
#include <unistd.h>
#endif

#define TAG "EngineGame"
#define BUFFER "Ljava/nio/ByteBuffer;"

static JavaVM *vm;
static jclass activity, graphics, digest;
static jmethodID notify_error, text_method, image_method, outlines_method;
static jmethodID sha_create, sha_update, sha_finish;

#ifdef ENGINE_ANDROID_DIAGNOSTICS
// NativeAOT fail-fast messages go directly to fd 2, bypassing Console.Error.
// Log chunks immediately, even a partial final line. No managed callbacks or
// abort handler: the VM and Android still handle fatal signals normally.
static void *read_stderr(void *arg) {
    int fd = (int)(intptr_t)arg;
    pthread_detach(pthread_self());
    char message[3072];
    for (;;) {
        ssize_t count = read(fd, message, sizeof(message) - 1);
        if (count < 0 && errno == EINTR) continue;
        if (count <= 0) break;
        message[count] = 0;
        __android_log_print(ANDROID_LOG_ERROR, TAG, "native stderr: %s", message);
    }
    close(fd);
    return NULL;
}

// One diagnostic reader per process, across surface and activity changes.
// On setup failure leave stderr alone and keep running the original test.
static int capture_stderr(void) {
    int fds[2];
    if (pipe2(fds, O_CLOEXEC) != 0) return -1;
    pthread_t thread;
    if (fds[0] <= STDERR_FILENO || fds[1] <= STDERR_FILENO ||
            pthread_create(&thread, NULL, read_stderr, (void *)(intptr_t)fds[0]) != 0) {
        close(fds[0]);
        close(fds[1]);
        return -1;
    }
    int result = dup3(fds[1], STDERR_FILENO, O_CLOEXEC);
    close(fds[1]); // reader sees EOF if dup3 failed
    return result;
}
#endif

// Opt-in diagnostics. Observe the actions visible through Android's signal
// chain without installing a handler, changing signal masks or sending signals.
int android_handlers(int compare) {
    static struct sigaction before[65];
    static unsigned char valid[65];
    for (int n = 1; n <= 64; ++n) {
        if (n == SIGKILL || n == SIGSTOP) continue;
        struct sigaction current = {0};
        int ok = sigaction(n, NULL, &current) == 0;
        if (!compare) {
            valid[n] = ok;
            before[n] = current;
        } else if (valid[n] != ok || (ok && (before[n].sa_handler != current.sa_handler ||
                   ((before[n].sa_flags ^ current.sa_flags) & SA_SIGINFO)))) return n;
    }
    return valid[SIGUSR1] && valid[SIGSEGV] && valid[SIGQUIT] ? 0 : -1;
}

static int failed(JNIEnv *env) {
    if (!(*env)->ExceptionCheck(env)) return 0;
    (*env)->ExceptionDescribe(env);
    (*env)->ExceptionClear(env);
    return 1;
}

// Called on the single owner thread before any managed services are used.
// These classes stay loaded for the lifetime of the process, as does V8.
int android_init(JNIEnv *env, jclass cls) {
    if (vm) return 0;
    JavaVM *runtime = NULL;
    if ((*env)->GetJavaVM(env, &runtime) != JNI_OK) return -1;
    jmethodID get_graphics = (*env)->GetStaticMethodID(env, cls, "graphicsClass", "()Ljava/lang/Class;");
    if (failed(env) || !get_graphics) return -1;
    jclass g = (*env)->CallStaticObjectMethod(env, cls, get_graphics);
    if (failed(env) || !g) return -1;
    jclass md = (*env)->FindClass(env, "java/security/MessageDigest");
    if (failed(env) || !md) return -1;

    notify_error = (*env)->GetStaticMethodID(env, cls, "error", "(" BUFFER ")V");
    if (failed(env) || !notify_error) return -1;
    text_method = (*env)->GetStaticMethodID(env, g, "text",
            "(Ljava/lang/String;FIF" BUFFER BUFFER BUFFER "III)V");
    if (failed(env) || !text_method) return -1;
    image_method = (*env)->GetStaticMethodID(env, g, "image", "(" BUFFER BUFFER ")J");
    if (failed(env) || !image_method) return -1;
    outlines_method = (*env)->GetStaticMethodID(env, g, "outlines",
            "(Ljava/lang/String;IILjava/lang/String;)[B");
    if (failed(env) || !outlines_method) return -1;
    sha_create = (*env)->GetStaticMethodID(env, md, "getInstance",
            "(Ljava/lang/String;)Ljava/security/MessageDigest;");
    if (failed(env) || !sha_create) return -1;
    sha_update = (*env)->GetMethodID(env, md, "update", "(" BUFFER ")V");
    if (failed(env) || !sha_update) return -1;
    sha_finish = (*env)->GetMethodID(env, md, "digest", "()[B");
    if (failed(env) || !sha_finish) return -1;

    activity = (*env)->NewGlobalRef(env, cls);
    if (failed(env) || !activity) return -1;
    graphics = (*env)->NewGlobalRef(env, g);
    if (failed(env) || !graphics) goto fail;
    digest = (*env)->NewGlobalRef(env, md);
    if (failed(env) || !digest) goto fail;
#ifdef ENGINE_ANDROID_DIAGNOSTICS
    __android_log_print(ANDROID_LOG_INFO, TAG, "native stderr capture %s",
                        capture_stderr() >= 0 ? "enabled" : "unavailable");
#endif
    vm = runtime;
    return 0;
fail:
    (*env)->DeleteGlobalRef(env, activity);
    if (graphics) (*env)->DeleteGlobalRef(env, graphics);
    return -1;
}

typedef struct { JNIEnv *env; int attached; } Call;

static JNIEnv *begin(Call *call) {
    if (!vm) return NULL;
    JNIEnv *env = NULL;
    call->attached = 0;
    int result = (*vm)->GetEnv(vm, (void **)&env, JNI_VERSION_1_6);
    if (result == JNI_EDETACHED) {
        if ((*vm)->AttachCurrentThread(vm, &env, NULL) != JNI_OK) return NULL;
        call->attached = 1;
    } else if (result != JNI_OK) return NULL;
    if ((*env)->PushLocalFrame(env, 12) != JNI_OK) {
        failed(env);
        if (call->attached) (*vm)->DetachCurrentThread(vm);
        return NULL;
    }
    return call->env = env;
}

static int end(Call *call, int result) {
    JNIEnv *env = call->env;
    if (failed(env)) result = -1;
    (*env)->PopLocalFrame(env, NULL);
    if (call->attached) (*vm)->DetachCurrentThread(vm);
    return result;
}

ANativeWindow *android_window(JNIEnv *env, jobject surface) {
    if (!surface) return NULL;
    ANativeWindow *window = ANativeWindow_fromSurface(env, surface);
    if (failed(env)) {
        if (window) ANativeWindow_release(window);
        return NULL;
    }
    return window;
}

void android_release(ANativeWindow *window) {
    if (window) ANativeWindow_release(window);
}

int android_path(JNIEnv *env, jstring path, char *utf8, int capacity) {
    // Private directories contain only fixed ASCII names and the application id.
    if (!path || !utf8) return -1;
    int bytes = (*env)->GetStringUTFLength(env, path);
    if (bytes <= 0 || bytes >= capacity) return -1;
    (*env)->GetStringUTFRegion(env, path, 0, (*env)->GetStringLength(env, path), utf8);
    utf8[bytes] = 0;
    return failed(env) ? -1 : 0;
}

void android_log(const char *message) {
    if (message) __android_log_write(ANDROID_LOG_INFO, TAG, message);
}

void android_error(const char *message) {
    if (!message) return;
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) {
        __android_log_write(ANDROID_LOG_ERROR, TAG, message);
        return;
    }
    jobject bytes = (*env)->NewDirectByteBuffer(env, (void *)message, (jlong)strlen(message));
    if (bytes) (*env)->CallStaticVoidMethod(env, activity, notify_error, bytes);
    end(&call, 0);
}

// Every direct buffer is consumed synchronously. No managed memory is retained.
static jobject new_digest(JNIEnv *env) {
    jstring algorithm = (*env)->NewStringUTF(env, "SHA-256");
    if (!algorithm) return NULL;
    jobject hash = (*env)->CallStaticObjectMethod(env, digest, sha_create, algorithm);
    return failed(env) ? NULL : hash;
}

static int update(JNIEnv *env, jobject hash, const uint8_t *data, int size) {
    if (!hash || size < 0 || (!data && size)) return -1;
    if (!size) return 0;
    jobject bytes = (*env)->NewDirectByteBuffer(env, (void *)data, size);
    if (!bytes) return -1;
    (*env)->CallVoidMethod(env, hash, sha_update, bytes);
    return failed(env) ? -1 : 0;
}

static int finish(JNIEnv *env, jobject hash, uint8_t *output) {
    if (!hash || !output) return -1;
    jbyteArray bytes = (*env)->CallObjectMethod(env, hash, sha_finish);
    if (failed(env) || !bytes || (*env)->GetArrayLength(env, bytes) != 32) return -1;
    (*env)->GetByteArrayRegion(env, bytes, 0, 32, (jbyte *)output);
    return failed(env) ? -1 : 0;
}

int android_sha256(const uint8_t *data, int size, uint8_t *output) {
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return -1;
    jobject hash = new_digest(env);
    int rc = update(env, hash, data, size);
    return end(&call, rc == 0 ? finish(env, hash, output) : rc);
}

void *android_sha_open(void) {
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return NULL;
    jobject hash = new_digest(env);
    jobject handle = hash ? (*env)->NewGlobalRef(env, hash) : NULL;
    return end(&call, 0) == 0 ? handle : NULL;
}

int android_sha_update(void *hash, const uint8_t *data, int size) {
    Call call;
    JNIEnv *env = begin(&call);
    return env ? end(&call, update(env, hash, data, size)) : -1;
}

int android_sha_finish(void *hash, uint8_t *output) {
    Call call;
    JNIEnv *env = begin(&call);
    return env ? end(&call, finish(env, hash, output)) : -1;
}

void android_sha_close(void *hash) {
    if (!hash) return;
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return;
    (*env)->DeleteGlobalRef(env, hash);
    end(&call, 0);
}

int android_text(const uint16_t *text, int length, float pixels, int weight, float spacing,
                 float *metrics, float *advances, uint8_t *rgba, int width, int height, int padding) {
    if (length < 0 || length > INT_MAX / 4 || (!text && length) || !(pixels > 0)) return -1;
    if (rgba && (width <= 0 || height <= 0 || (int64_t)width * height > INT_MAX / 4)) return -1;
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return -1;
    static const uint16_t empty = 0;
    jstring string = (*env)->NewString(env, text ? text : &empty, length);
    if (!string) return end(&call, -1);
    jobject m = metrics ? (*env)->NewDirectByteBuffer(env, metrics, 4 * 4) : NULL;
    if (metrics && !m) return end(&call, -1);
    jobject a = advances && length ? (*env)->NewDirectByteBuffer(env, advances, length * 4) : NULL;
    if (advances && length && !a) return end(&call, -1);
    jobject p = rgba ? (*env)->NewDirectByteBuffer(env, rgba, width * height * 4) : NULL;
    if (rgba && !p) return end(&call, -1);
    (*env)->CallStaticVoidMethod(env, graphics, text_method, string, pixels, weight, spacing,
                                 m, a, p, width, height, padding);
    return end(&call, 0);
}

int android_outlines(const uint16_t *family, int length, int weight, int style,
                     const uint16_t *text, int text_length, uint8_t *utf8, int capacity) {
    if (length < 0 || (!family && length) || text_length < -1 || (!text && text_length > 0)
            || capacity < 0 || (!utf8 && capacity)) return -1;
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return -1;
    static const uint16_t empty = 0;
    jstring name = (*env)->NewString(env, family ? family : &empty, length);
    if (!name) return end(&call, -1);
    jstring glyphs = text_length < 0 ? NULL : (*env)->NewString(env, text ? text : &empty, text_length);
    if (text_length >= 0 && !glyphs) return end(&call, -1);
    jbyteArray result = (*env)->CallStaticObjectMethod(env, graphics, outlines_method, name, weight, style, glyphs);
    if (failed(env) || !result) return end(&call, -1);
    int count = (*env)->GetArrayLength(env, result);
    if (count > 0 && count <= capacity) (*env)->GetByteArrayRegion(env, result, 0, count, (jbyte *)utf8);
    return end(&call, count); // caller retries with this many bytes if too small
}

int android_image(const uint8_t *bytes, int size, int *width, int *height, uint8_t *rgba, int capacity) {
    if (!bytes || size <= 0 || !width || !height || (rgba && capacity <= 0)) return -1;
    Call call;
    JNIEnv *env = begin(&call);
    if (!env) return -1;
    jobject input = (*env)->NewDirectByteBuffer(env, (void *)bytes, size);
    if (!input) return end(&call, -1);
    jobject pixels = rgba ? (*env)->NewDirectByteBuffer(env, rgba, capacity) : NULL;
    if (rgba && !pixels) return end(&call, -1);
    jlong extent = (*env)->CallStaticLongMethod(env, graphics, image_method, input, pixels);
    if (end(&call, 0) != 0 || extent <= 0) return -1;
    *width = (int)(extent >> 32);
    *height = (int)(extent & UINT32_MAX);
    return *width > 0 && *height > 0 ? 0 : -1;
}

// One serial WebAudio mixer thread per context. A bounded blocking write keeps
// the device callback entirely outside JS and the managed heap.
typedef struct {
    AAudioStream *stream;
    int rate;
    int held;
} Output;

static void disconnect(Output *out) {
    if (out->stream) {
        AAudioStream_close(out->stream);
        out->stream = NULL;
    }
}

static int connect_audio(Output *out) {
    AAudioStreamBuilder *builder = NULL;
    aaudio_result_t rc = AAudio_createStreamBuilder(&builder);
    if (rc != AAUDIO_OK) return rc;
    AAudioStreamBuilder_setDirection(builder, AAUDIO_DIRECTION_OUTPUT);
    AAudioStreamBuilder_setSharingMode(builder, AAUDIO_SHARING_MODE_SHARED);
    AAudioStreamBuilder_setUsage(builder, AAUDIO_USAGE_GAME);
    AAudioStreamBuilder_setContentType(builder, AAUDIO_CONTENT_TYPE_SONIFICATION);
    AAudioStreamBuilder_setFormat(builder, AAUDIO_FORMAT_PCM_FLOAT);
    AAudioStreamBuilder_setSampleRate(builder, out->rate);
    AAudioStreamBuilder_setChannelCount(builder, 2);
    rc = AAudioStreamBuilder_openStream(builder, &out->stream);
    AAudioStreamBuilder_delete(builder);
    if (rc != AAUDIO_OK) return rc;
    rc = AAudioStream_requestStart(out->stream);
    if (rc != AAUDIO_OK) disconnect(out);
    return rc;
}

void *android_audio_open(int rate) {
    if (rate < 8000 || rate > 96000) return NULL;
    Output *out = calloc(1, sizeof(*out));
    if (!out) return NULL;
    out->rate = rate;
    int rc = connect_audio(out);
    if (rc != AAUDIO_OK) {
        __android_log_print(ANDROID_LOG_ERROR, TAG, "AAudio open: %s", AAudio_convertResultToText(rc));
        free(out);
        return NULL;
    }
    return out;
}

int android_audio_write(Output *out, const float *data, int frames) {
    if (!out || !data || frames < 0) return -1;
    if (out->held || !frames) return 0;
    if (!out->stream) {
        int rc = connect_audio(out);
        if (rc != AAUDIO_OK) return rc;
    }
    int written = AAudioStream_write(out->stream, data, frames, 50000000LL);
    if (written == AAUDIO_ERROR_DISCONNECTED) {
        disconnect(out);
        return 0;  // the next write reopens the default device after a route change
    }
    return written == AAUDIO_ERROR_TIMEOUT ? 0 : written;
}

int android_audio_hold(Output *out, int paused) {
    if (!out) return -1;
    out->held = paused;
    if (paused) disconnect(out);  // discard stale audio
    return 0;
}

void android_audio_close(Output *out) {
    if (!out) return;
    disconnect(out);
    free(out);
}
