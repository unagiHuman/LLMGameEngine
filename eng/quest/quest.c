#include <jni.h>

jobject quest_retain(JNIEnv *env, jobject activity, JavaVM **vm) {
    if ((*env)->GetJavaVM(env, vm) != JNI_OK) return NULL;
    return (*env)->NewGlobalRef(env, activity);
}
void quest_release(JNIEnv *env, jobject reference) {
    (*env)->DeleteGlobalRef(env, reference);
}
