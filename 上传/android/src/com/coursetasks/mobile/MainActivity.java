package com.coursetasks.mobile;

import android.app.Activity;
import android.appwidget.AppWidgetManager;
import android.content.ComponentName;
import android.content.Intent;
import android.content.res.Configuration;
import android.graphics.Insets;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.WindowInsetsController;
import android.view.inputmethod.InputMethodManager;
import android.webkit.CookieManager;
import android.webkit.WebResourceError;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import android.window.OnBackInvokedCallback;
import android.window.OnBackInvokedDispatcher;
import org.json.JSONException;
import org.json.JSONObject;
import org.json.JSONTokener;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.concurrent.CompletableFuture;
import java.util.concurrent.ExecutionException;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.TimeoutException;

public final class MainActivity extends Activity implements TaskDashboard.Actions {
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private TaskStore store;
    private TaskDashboard dashboard;
    private FrameLayout root;
    private LinearLayout browser;
    private WebView collector, site;
    private TextView siteTitle;
    private Button confirm;
    private PortalReader reader;
    private CompletableFuture<String> navigation;
    private boolean navigationStarted;
    private OnBackInvokedCallback browserBack;
    private String signingIn;
    private boolean syncing;
    private boolean destroyed;

    @Override public void onCreate(Bundle saved) {
        super.onCreate(saved);
        store = TaskStore.read(this);
        root = new FrameLayout(this);
        root.setOnApplyWindowInsetsListener((view, insets) -> {
            if (Build.VERSION.SDK_INT >= 35) {
                Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                Insets keyboard = insets.getInsets(WindowInsets.Type.ime());
                view.setPadding(bars.left, bars.top, bars.right, Math.max(bars.bottom, keyboard.bottom));
                return WindowInsets.CONSUMED;
            }
            return insets;
        });
        setContentView(root);
        setSystemColors();
        root.requestApplyInsets();

        CookieManager.getInstance().setAcceptCookie(true);
        createCollector();
        dashboard = new TaskDashboard(this, this);
        dashboard.setState(store);
        root.addView(dashboard, match());
        createBrowser();
        reader = new PortalReader(new BrowserPage(), read(R.raw.courses), read(R.raw.work_frame), read(R.raw.work_rows));
        acceptIntent(getIntent());
    }

    private void createCollector() {
        collector = website();
        collector.setAlpha(0f);
        collector.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
        collector.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                boolean blocked = request.isForMainFrame() && !PortalReader.portal(request.getUrl().toString());
                if (blocked && navigation != null) navigation.completeExceptionally(new IOException("平台要求重新登录"));
                return blocked;
            }
            @Override public void onPageStarted(WebView view, String url, android.graphics.Bitmap icon) {
                navigationStarted = true;
            }
            @Override public void onPageFinished(WebView view, String url) {
                if (navigation != null && navigationStarted && PortalReader.portal(url) && url.equals(view.getUrl()))
                    navigation.complete(url);
            }
            @Override public void onReceivedError(WebView view, WebResourceRequest request, WebResourceError error) {
                if (navigation != null && request.isForMainFrame())
                    navigation.completeExceptionally(new IOException("课程网站加载失败，请检查网络"));
            }
        });
        root.addView(collector, match());
    }

    private void createBrowser() {
        browser = new LinearLayout(this);
        browser.setOrientation(LinearLayout.VERTICAL);
        browser.setBackgroundColor(rootColor());
        browser.setVisibility(View.GONE);
        LinearLayout bar = new LinearLayout(this);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.setPadding(dp(5), dp(4), dp(5), dp(4));
        Button back = new Button(this);
        back.setText("关闭");
        back.setOnClickListener(view -> closeSite(false));
        bar.addView(back);
        siteTitle = new TextView(this);
        siteTitle.setGravity(Gravity.CENTER);
        siteTitle.setSingleLine();
        siteTitle.setEllipsize(TextUtils.TruncateAt.MIDDLE);
        siteTitle.setTextSize(14);
        siteTitle.setTextColor(isDark() ? 0xffecf1fa : 0xff172233);
        bar.addView(siteTitle, new LinearLayout.LayoutParams(0, dp(44), 1));
        confirm = new Button(this);
        confirm.setText("已登录");
        confirm.setOnClickListener(view -> closeSite(true));
        bar.addView(confirm);
        browser.addView(bar);
        site = website();
        CookieManager.getInstance().setAcceptThirdPartyCookies(site, true);
        site.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                return request.isForMainFrame() && !"https".equalsIgnoreCase(request.getUrl().getScheme());
            }
            @Override public void onPageStarted(WebView view, String url, android.graphics.Bitmap icon) {
                siteTitle.setText(Uri.parse(url).getHost());
            }
            @Override public void onPageFinished(WebView view, String url) {
                if (resetSiteHistory && browser.getVisibility() == View.VISIBLE && url.equals(view.getUrl())) {
                    view.clearHistory();
                    resetSiteHistory = false;
                }
            }
        });
        browser.addView(site, new LinearLayout.LayoutParams(-1, 0, 1));
        root.addView(browser, match());
    }

    @Override public void refresh() {
        if (syncing || destroyed) return;
        ArrayList<String> active = new ArrayList<>();
        for (String key : TaskStore.PLATFORMS) if (store.connected(key)) active.add(key);
        if (active.isEmpty()) { toast("请先登录课堂派或学习通"); return; }
        syncing = true;
        dashboard.setBusy(true);
        executor.execute(() -> {
            Map<String, PortalReader.Result> results = new LinkedHashMap<>();
            ArrayList<String> issues = new ArrayList<>();
            for (String key : active) {
                try {
                    String platform = TaskStore.label(key);
                    PortalReader.Result result = reader.collect(key, (count, total, detail) -> ui.post(() -> {
                        if (!destroyed) dashboard.updateProgress(platform + " · " + detail, count, total);
                    }));
                    if (result.failures > 0) issues.add(platform + "有 " + result.failures + " 项读取失败");
                    results.put(key, result);
                } catch (InterruptedException stopped) {
                    Thread.currentThread().interrupt();
                    return;
                } catch (Exception failure) {
                    issues.add(TaskStore.label(key) + " · " + (failure.getMessage() == null ? "同步失败" : failure.getMessage()));
                }
            }
            ui.post(() -> {
                if (destroyed) return;
                for (Map.Entry<String, PortalReader.Result> entry : results.entrySet())
                    store.replacePlatform(entry.getKey(), entry.getValue());
                if (!results.isEmpty()) store.refreshedAt = System.currentTimeMillis();
                store.warnings.clear();
                store.warnings.addAll(issues);
                syncing = false;
                dashboard.setBusy(false);
                save();
                toast(issues.isEmpty() ? "同步完成" : results.isEmpty() ? "同步未完成，已保留待办" : "部分同步完成");
            });
        });
    }

    @Override public void login(String platform) {
        if (!syncing) openSite(PortalReader.login(platform), platform);
    }

    @Override public void open(TaskStore.Item task) {
        String url = PortalReader.allowed(task.url, PortalReader.login(task.platform), task.platform);
        if (url.isEmpty()) { toast("任务链接不可用"); return; }
        openSite(url, null);
    }

    @Override public void complete(TaskStore.Item task) {
        if (!store.done.add(task.id)) store.done.remove(task.id);
        save();
    }

    @Override public void pinWidget() {
        AppWidgetManager manager = AppWidgetManager.getInstance(this);
        if (manager.isRequestPinAppWidgetSupported())
            manager.requestPinAppWidget(new ComponentName(this, CourseWidget.class), null, null);
        else toast("请长按桌面，在小组件列表里选择课程待办");
    }

    private void save() {
        store.save(this);
        dashboard.setState(store);
        CourseWidget.refresh(this);
    }

    private void openSite(String url, String platform) {
        if (!PortalReader.portal(url)) return;
        if (browser.getVisibility() == View.VISIBLE) closeSite(false);
        View focus = getCurrentFocus();
        if (focus != null) {
            getSystemService(InputMethodManager.class).hideSoftInputFromWindow(focus.getWindowToken(), 0);
            focus.clearFocus();
        }
        signingIn = platform;
        resetSiteHistory = true;
        confirm.setVisibility(platform != null ? View.VISIBLE : View.GONE);
        browser.setVisibility(View.VISIBLE);
        dashboard.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO_HIDE_DESCENDANTS);
        if (Build.VERSION.SDK_INT >= 33) {
            browserBack = this::backFromSite;
            getOnBackInvokedDispatcher().registerOnBackInvokedCallback(
                OnBackInvokedDispatcher.PRIORITY_DEFAULT, browserBack);
        }
        site.loadUrl(url);
    }

    private boolean resetSiteHistory;

    private void closeSite(boolean confirmed) {
        String previous = signingIn;
        signingIn = null;
        browser.setVisibility(View.GONE);
        dashboard.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_AUTO);
        site.stopLoading();
        resetSiteHistory = true;
        if (Build.VERSION.SDK_INT >= 33 && browserBack != null) {
            getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback(browserBack);
            browserBack = null;
        }
        if (confirmed && previous != null) {
            CookieManager.getInstance().flush();
            store.connect(previous);
            save();
            refresh();
        }
    }

    private void backFromSite() {
        if (!resetSiteHistory && site.canGoBack()) site.goBack();
        else closeSite(false);
    }

    @Override public void onBackPressed() {
        if (browser.getVisibility() == View.VISIBLE) backFromSite();
        else super.onBackPressed();
    }

    @Override protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        acceptIntent(intent);
    }

    private void acceptIntent(Intent intent) {
        if (intent == null) return;
        String action = intent.getStringExtra("courseAction");
        if ("refresh".equals(action)) {
            if (browser.getVisibility() == View.VISIBLE) closeSite(false);
            refresh();
        } else if ("task".equals(action)) {
            TaskStore.Item item = store.find(intent.getStringExtra("courseTask"));
            if (item != null) open(item);
        }
        intent.removeExtra("courseAction");
        intent.removeExtra("courseTask");
    }

    @Override protected void onResume() {
        super.onResume();
        if (dashboard != null) dashboard.setState(store);
        CourseWidget.refresh(this);
    }

    @Override protected void onDestroy() {
        destroyed = true;
        executor.shutdownNow();
        if (Build.VERSION.SDK_INT >= 33 && browserBack != null)
            getOnBackInvokedDispatcher().unregisterOnBackInvokedCallback(browserBack);
        if (navigation != null) navigation.cancel(true);
        root.removeView(collector);
        browser.removeView(site);
        collector.destroy();
        site.destroy();
        super.onDestroy();
    }

    private final class BrowserPage implements PortalReader.Page {
        @Override public void load(String url) throws Exception {
            if (!PortalReader.portal(url)) throw new IOException("课程网站地址无效");
            CompletableFuture<String> request = new CompletableFuture<>();
            ui.post(() -> {
                if (destroyed) { request.cancel(false); return; }
                navigation = request;
                navigationStarted = false;
                collector.loadUrl(url);
            });
            try { await(request, 28, "课程网页加载超时"); }
            finally {
                ui.post(() -> {
                    if (navigation != request || destroyed) return;
                    navigation = null;
                    if (!request.isDone()) collector.stopLoading();
                });
            }
        }

        @Override public Object evaluate(String script) throws Exception {
            CompletableFuture<Object> request = new CompletableFuture<>();
            ui.post(() -> {
                if (destroyed) { request.cancel(false); return; }
                if (!PortalReader.portal(collector.getUrl())) {
                    request.completeExceptionally(new IOException("课程网页未就绪"));
                    return;
                }
                collector.evaluateJavascript(script, response -> {
                    if (response == null) { request.complete(JSONObject.NULL); return; }
                    try { request.complete(new JSONTokener(response).nextValue()); }
                    catch (JSONException error) { request.completeExceptionally(new IOException("无法读取课程网页")); }
                });
            });
            return await(request, 8, "课程网页读取超时");
        }

        @Override public String classroomToken() throws Exception {
            CompletableFuture<String> request = new CompletableFuture<>();
            ui.post(() -> {
                String cookies = CookieManager.getInstance().getCookie(PortalReader.CLASSROOM);
                if (cookies != null) for (String cookie : cookies.split(";")) {
                    String part = cookie.trim();
                    if (part.startsWith("token=")) { request.complete(part.substring(6)); return; }
                }
                request.complete("");
            });
            return await(request, 5, "课堂派会话读取超时");
        }
    }

    private static <T> T await(CompletableFuture<T> request, int seconds, String timeout) throws Exception {
        try { return request.get(seconds, TimeUnit.SECONDS); }
        catch (TimeoutException error) { throw new IOException(timeout); }
        catch (ExecutionException error) {
            if (error.getCause() instanceof IOException) throw (IOException)error.getCause();
            throw new IOException("课程网页操作失败", error);
        }
    }

    private String read(int resource) {
        try (InputStream stream = getResources().openRawResource(resource);
             ByteArrayOutputStream output = new ByteArrayOutputStream()) {
            byte[] block = new byte[2048];
            int received;
            while ((received = stream.read(block)) != -1) output.write(block, 0, received);
            return new String(output.toByteArray(), StandardCharsets.UTF_8);
        } catch (IOException error) { throw new IllegalStateException(error); }
    }

    private WebView website() {
        WebView view = new WebView(this);
        WebSettings options = view.getSettings();
        options.setJavaScriptEnabled(true);
        options.setDomStorageEnabled(true);
        options.setAllowFileAccess(false);
        options.setAllowContentAccess(false);
        options.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        return view;
    }

    private void setSystemColors() {
        int canvas = rootColor();
        root.setBackgroundColor(canvas);
        getWindow().setStatusBarColor(canvas);
        getWindow().setNavigationBarColor(canvas);
        if (Build.VERSION.SDK_INT >= 30 && getWindow().getInsetsController() != null) {
            int masks = WindowInsetsController.APPEARANCE_LIGHT_STATUS_BARS | WindowInsetsController.APPEARANCE_LIGHT_NAVIGATION_BARS;
            getWindow().getInsetsController().setSystemBarsAppearance(isDark() ? 0 : masks, masks);
        } else {
            int appearance = View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR;
            if (Build.VERSION.SDK_INT >= 26) appearance |= View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR;
            root.setSystemUiVisibility(isDark() ? 0 : appearance);
        }
    }

    private boolean isDark() {
        return (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
            == Configuration.UI_MODE_NIGHT_YES;
    }
    private int rootColor() { return isDark() ? 0xff101720 : 0xfff2f5fa; }
    private void toast(String message) { Toast.makeText(this, message, Toast.LENGTH_SHORT).show(); }
    private int dp(int value) { return Math.round(value * getResources().getDisplayMetrics().density); }
    private static FrameLayout.LayoutParams match() { return new FrameLayout.LayoutParams(-1, -1); }
}
