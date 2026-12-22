#define PY_SSIZE_T_CLEAN
#include <Python/Python.h>
#import <JavaScriptCore/JavaScriptCore.h>
#import "SiphonPython.h"

static BOOL (^eventBlock)(NSString *, NSString *);
static PyObject *engine;

// ---------- The module `_siphon` that Python sees ----------
static PyObject *siphon_event(PyObject *self, PyObject *args) {
    const char *job, *json;
    if (!PyArg_ParseTuple(args, "ss", &job, &json)) return NULL;
    NSString *j = @(job), *d = @(json);
    BOOL stop = NO;
    Py_BEGIN_ALLOW_THREADS
    @autoreleasepool { if (eventBlock && j && d) stop = eventBlock(j, d); }
    Py_END_ALLOW_THREADS
    return PyLong_FromLong(stop ? 1 : 0);
}

static PyObject *siphon_run_js(PyObject *self, PyObject *args) {
    const char *source; Py_ssize_t length;
    if (!PyArg_ParseTuple(args, "s#", &source, &length)) return NULL;
    NSString *code = [[NSString alloc] initWithBytes:source length:(NSUInteger)length encoding:NSUTF8StringEncoding];
    NSString *error = nil, *printed = nil;
    Py_BEGIN_ALLOW_THREADS
    printed = [SiphonPython runJavaScript:code ?: @"" error:&error];
    Py_END_ALLOW_THREADS
    if (!printed) { PyErr_SetString(PyExc_RuntimeError, (error ?: @"unknown error").UTF8String); return NULL; }
    return PyUnicode_FromString(printed.UTF8String);
}

static PyMethodDef methods[] = {
    {"event", siphon_event, METH_VARARGS, "Tells the app something; returns 1 when the user pressed Stop."},
    {"run_js", siphon_run_js, METH_VARARGS, "Runs JavaScript and returns what it printed."},
    {NULL, NULL, 0, NULL}
};
static struct PyModuleDef definition = {PyModuleDef_HEAD_INIT, "_siphon", NULL, -1, methods, NULL, NULL, NULL, NULL};
static PyObject *PyInit__siphon(void) { return PyModule_Create(&definition); }

static NSString *pythonError(void) {
    PyObject *e = PyErr_GetRaisedException();
    if (!e) return @"Unknown Python error.";
    PyObject *text = PyObject_Repr(e);
    const char *c = text ? PyUnicode_AsUTF8(text) : NULL;
    NSString *s = c ? @(c) : @"Unknown Python error.";
    Py_XDECREF(text); Py_DECREF(e); PyErr_Clear();
    return s;
}

@implementation SiphonPython

+ (BOOL (^)(NSString *, NSString *))onEvent { return eventBlock; }
+ (void)setOnEvent:(BOOL (^)(NSString *, NSString *))block { eventBlock = [block copy]; }

+ (NSString *)startWithHome:(NSString *)home folders:(NSArray<NSString *> *)folders {
    if (engine) return nil;
    PyPreConfig pre; PyPreConfig_InitIsolatedConfig(&pre); pre.utf8_mode = 1;
    PyStatus status = Py_PreInitialize(&pre);
    if (PyStatus_Exception(status)) return @(status.err_msg ?: "Python could not start.");
    PyImport_AppendInittab("_siphon", PyInit__siphon);

    PyConfig config; PyConfig_InitIsolatedConfig(&config);
    config.buffered_stdio = 0; config.write_bytecode = 0; config.install_signal_handlers = 0; config.module_search_paths_set = 1;
    status = PyConfig_SetBytesString(&config, &config.home, home.fileSystemRepresentation);
    // Python finds its compiled parts relative to the app's own program file.
    if (!PyStatus_Exception(status)) status = PyConfig_SetBytesString(&config, &config.executable, NSBundle.mainBundle.executablePath.fileSystemRepresentation);
    for (NSString *folder in folders) {
        if (PyStatus_Exception(status)) break;
        wchar_t *wide = Py_DecodeLocale(folder.fileSystemRepresentation, NULL);
        status = PyWideStringList_Append(&config.module_search_paths, wide);
        PyMem_RawFree(wide);
    }
    if (!PyStatus_Exception(status)) status = Py_InitializeFromConfig(&config);
    PyConfig_Clear(&config);
    if (PyStatus_Exception(status)) return [NSString stringWithFormat:@"Python could not start: %s", status.err_msg ?: "unknown"];

    NSString *problem = nil;
    engine = PyImport_ImportModule("siphon_engine");
    if (!engine) problem = pythonError();
    PyEval_SaveThread(); // Let other threads use Python from here on.
    return problem;
}

+ (NSString *)call:(NSString *)function json:(NSString *)json {
    PyGILState_STATE state = PyGILState_Ensure();
    NSString *answer = nil;
    PyObject *result = engine ? PyObject_CallMethod(engine, function.UTF8String, "s", json.UTF8String) : NULL;
    const char *c = result ? PyUnicode_AsUTF8(result) : NULL;
    if (c) answer = @(c);
    else {
        NSString *why = engine ? pythonError() : @"The download engine isn't running.";
        NSData *data = [NSJSONSerialization dataWithJSONObject:@{@"ok": @NO, @"error": why} options:0 error:nil];
        answer = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    }
    Py_XDECREF(result);
    PyGILState_Release(state);
    return answer;
}

+ (NSString *)runJavaScript:(NSString *)code error:(NSString **)error {
    @autoreleasepool {
        JSContext *context = [[JSContext alloc] init];
        NSMutableArray<NSString *> *lines = [NSMutableArray array];
        __block NSString *thrown = nil;
        context.exceptionHandler = ^(JSContext *c, JSValue *value) { if (!thrown) thrown = [value toString] ?: @"JavaScript error"; };
        context[@"__print"] = ^(NSString *line) { [lines addObject:line ?: @""]; };
        [context evaluateScript:@"var console = { log: function () { __print(Array.prototype.map.call(arguments, String).join(' ')); } };"
                                 "console.error = console.warn = console.info = console.debug = function () {};"];
        [context evaluateScript:code];
        if (thrown) { if (error) *error = [thrown copy]; return nil; }
        return [lines componentsJoinedByString:@"\n"];
    }
}

@end
