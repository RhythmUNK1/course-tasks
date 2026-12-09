package com.coursetasks.mobile;

import org.json.JSONArray;
import org.json.JSONObject;
import java.io.IOException;
import java.net.URI;
import java.util.ArrayList;
import java.util.Locale;
import java.util.concurrent.Callable;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

final class PortalReader {
    static final String CLASSROOM = "https://www.ketangpai.com/";
    static final String COURSES = "https://mooc1.chaoxing.com/visit/interaction";
    private static final String CHAOXING_LOGIN = "https://passport2.chaoxing.com/login?fid=&refer=https%3A%2F%2Fi.chaoxing.com%2F";
    private static final Pattern REMAINING = Pattern.compile("剩余\\s*(?:(\\d+)\\s*天)?\\s*(?:(\\d+)\\s*小时)?\\s*(?:(\\d+)\\s*分钟)?");
    private static final Pattern UNFINISHED = Pattern.compile("未交|未提交|待完成");

    interface Page {
        void load(String url) throws Exception;
        Object evaluate(String script) throws Exception;
        String classroomToken() throws Exception;
    }

    interface Progress { void send(int completed, int total, String detail); }

    static final class Result {
        final ArrayList<TaskStore.Item> tasks = new ArrayList<>();
        int failures;
    }

    private final Page page;
    private final String listCourses, findWork, readWork;
    private int requestNumber;

    PortalReader(Page page, String listCourses, String findWork, String readWork) {
        this.page = page;
        this.listCourses = listCourses;
        this.findWork = findWork;
        this.readWork = readWork;
    }

    static String login(String key) { return TaskStore.CLASSROOM.equals(key) ? CLASSROOM : CHAOXING_LOGIN; }

    static String allowed(String value, String base, String key) {
        if (value == null || value.trim().isEmpty()) return "";
        try {
            URI url = URI.create(base).resolve(value.trim());
            String host = url.getHost();
            if (!"https".equalsIgnoreCase(url.getScheme()) || url.getUserInfo() != null || host == null) return "";
            host = host.toLowerCase(Locale.ROOT);
            String domain = TaskStore.CLASSROOM.equals(key) ? "ketangpai.com" : "chaoxing.com";
            return host.equals(domain) || host.endsWith("." + domain) ? url.toASCIIString() : "";
        } catch (IllegalArgumentException ignored) { return ""; }
    }

    static boolean portal(String url) {
        return url != null && url.regionMatches(true, 0, "https://", 0, 8)
            && (!allowed(url, CLASSROOM, TaskStore.CLASSROOM).isEmpty()
                || !allowed(url, COURSES, TaskStore.CHAOXING).isEmpty());
    }

    private static <T> T until(Callable<T> probe, long timeout) throws Exception {
        long end = System.nanoTime() + timeout * 1000000;
        do {
            T value = probe.call();
            if (value != null && value != JSONObject.NULL) return value;
            Thread.sleep(160);
        } while (System.nanoTime() < end);
        return null;
    }

    Result collect(String key, Progress report) throws Exception {
        report.send(0, 0, "连接课程平台");
        return TaskStore.CLASSROOM.equals(key) ? classroom(report) : chaoxing(report);
    }

    private JSONObject post(String method, JSONObject body, String token) throws Exception {
        int id = ++requestNumber;
        String url = "https://openapiv5.ketangpai.com/Futurev2/Todo/" + method;
        JSONObject init = TaskStore.object("method", "POST", "headers",
            TaskStore.object("content-type", "application/json;charset=UTF-8", "token", token), "body", body.toString());
        page.evaluate("(() => {window.__coursePanelResponse=null;fetch(" + JSONObject.quote(url) + "," + init +
            ").then(r=>r.json()).then(data=>window.__coursePanelResponse={id:" + id + ",data})" +
            ".catch(()=>window.__coursePanelResponse={id:" + id + ",failed:true});return true;})()");
        JSONObject reply = until(() -> {
            Object value = page.evaluate("window.__coursePanelResponse || null");
            if (!(value instanceof JSONObject)) return null;
            JSONObject result = (JSONObject)value;
            return result.optInt("id") == id ? result : null;
        }, 23000);
        if (reply == null || reply.optBoolean("failed") || reply.optJSONObject("data") == null)
            throw new IOException("课堂派请求超时或网络不可用");
        return reply.optJSONObject("data");
    }

    private Result classroom(Progress report) throws Exception {
        String key = TaskStore.CLASSROOM;
        page.load(CLASSROOM);
        String token = until(() -> {
            String present = page.classroomToken();
            return present == null || present.isEmpty() ? null : present;
        }, 2500);
        if (token == null) throw new IOException("登录可能已过期，请重新登录");
        JSONObject menu = post("getTodoMenuList", new JSONObject(), token);
        if (menu.optInt("code") != 10000) throw new IOException("课堂派登录失效或接口有变化");
        JSONArray rawTypes = rows(menu);
        ArrayList<Integer> types = new ArrayList<>();
        for (int i = 0; i < rawTypes.length(); i++) {
            JSONObject row = rawTypes.optJSONObject(i);
            if (row != null && category(row.optInt("type")) != null) types.add(row.optInt("type"));
        }
        Result result = new Result();
        for (int index = 0; index < types.size(); index++) {
            int kind = types.get(index);
            int total = 1;
            int limit = 50;
            try {
                for (int number = 1; number <= total && number <= 30; number++) {
                    JSONObject response = post("getTodoList", TaskStore.object("type", kind, "limit", limit, "page", number), token);
                    if (response.optInt("code") != 10000 && limit == 50) {
                        limit = 10;
                        response = post("getTodoList", TaskStore.object("type", kind, "limit", limit, "page", number), token);
                    }
                    if (response.optInt("code") != 10000) throw new IOException("分类读取失败");
                    total = response.optJSONObject("data") == null ? 1 : response.optJSONObject("data").optInt("pageTotal", 1);
                    JSONArray items = rows(response);
                    for (int i = 0; i < items.length(); i++) {
                        JSONObject source = items.optJSONObject(i);
                        if (source == null || source.optString("contenttitle").trim().isEmpty()) continue;
                        Object rawLink = source.opt("link");
                        JSONArray links = rawLink instanceof JSONArray ? (JSONArray)rawLink : new JSONArray().put(rawLink);
                        String link = "";
                        for (int j = 0; j < links.length() && link.isEmpty(); j++) {
                            Object candidate = links.opt(j);
                            String raw = candidate instanceof JSONObject
                                ? ((JSONObject)candidate).optString("url", ((JSONObject)candidate).optString("href"))
                                : candidate instanceof String ? (String)candidate : "";
                            link = allowed(raw, CLASSROOM, key);
                        }
                        long deadline = source.optLong("endtime");
                        if (deadline > 0 && deadline < 100000000000L) deadline *= 1000;
                        result.tasks.add(new TaskStore.Item(TaskStore.object(
                            "id", "ketangpai:" + source.optString("id") + ":" + source.optString("contentid"),
                            "platform", key, "title", source.optString("contenttitle").trim(),
                            "course", source.optString("coursename"), "category", source.optString("contenttypename", category(kind)),
                            "deadline", deadline, "url", link.isEmpty() ? CLASSROOM : link,
                            "destination", link.isEmpty() || CLASSROOM.equals(link) ? "打开平台" : "打开任务")));
                    }
                }
                if (total > 30) result.failures++;
            } catch (InterruptedException cancelled) { throw cancelled; }
            catch (Exception error) { result.failures++; }
            report.send(index + 1, types.size(), "已处理 " + (index + 1) + "/" + types.size() + " 类");
        }
        return result;
    }

    private Result chaoxing(Progress report) throws Exception {
        String key = TaskStore.CHAOXING;
        page.load(COURSES);
        JSONArray[] pending = { null };
        long[] changed = { 0 };
        JSONArray stable = until(() -> {
            Object data = page.evaluate(listCourses);
            if (!(data instanceof JSONArray) || ((JSONArray)data).length() == 0) return null;
            JSONArray found = (JSONArray)data;
            if (pending[0] == null || found.length() != pending[0].length()) changed[0] = System.nanoTime();
            pending[0] = found;
            return System.nanoTime() - changed[0] >= 350000000L ? found : null;
        }, 7500);
        JSONArray courses = stable == null ? pending[0] : stable;
        if (courses == null || courses.length() == 0) throw new IOException("未读到课程列表，请检查登录");
        Result result = new Result();
        report.send(0, courses.length(), "打开课程");
        for (int i = 0; i < courses.length(); i++) {
            try {
                JSONObject course = courses.getJSONObject(i);
                String middle = allowed(course.optString("url"), COURSES, key);
                if (middle.isEmpty()) throw new IOException("课程链接不可用");
                page.load(middle);
                Object title = page.evaluate("document.title.trim()");
                String frame = until(() -> {
                    Object value = page.evaluate(findWork);
                    return value instanceof String ? (String)value : null;
                }, 8500);
                String work = allowed(frame, middle, key);
                if (work.isEmpty()) throw new IOException("未找到作业入口");
                page.load(work);
                int[] prior = { -1 };
                long[] changedAt = { 0 };
                JSONArray items = until(() -> {
                    Object value = page.evaluate(readWork);
                    if (!(value instanceof JSONObject)) return null;
                    JSONObject snapshot = (JSONObject)value;
                    if (snapshot.optBoolean("redirected")) throw new IOException("登录已过期");
                    JSONArray read = snapshot.optJSONArray("rows");
                    if (read == null) return null;
                    boolean settled = snapshot.optBoolean("settled");
                    if (!settled || prior[0] != read.length()) changedAt[0] = System.nanoTime();
                    prior[0] = read.length();
                    return settled && System.nanoTime() - changedAt[0] >= 720000000L ? read : null;
                }, 12000);
                if (items == null) throw new IOException("作业列表尚未加载完成");
                for (int j = 0; j < items.length(); j++) {
                    JSONObject raw = items.optJSONObject(j);
                    if (raw == null || !UNFINISHED.matcher(raw.optString("state")).find()) continue;
                    String name = raw.optString("title");
                    String time = raw.optString("timing");
                    long remaining = remaining(time);
                    String link = allowed(raw.optString("link"), work, key);
                    result.tasks.add(new TaskStore.Item(TaskStore.object(
                        "id", "chaoxing:" + course.optString("course") + ":" + course.optString("group") + ":" + name,
                        "platform", key, "course", title instanceof String ? title : "", "title", name, "category", "作业",
                        "deadline", remaining > 0 ? System.currentTimeMillis() + remaining : 0, "overdueFlag", time.contains("已结束"),
                        "url", link.isEmpty() ? work : link, "destination", link.isEmpty() || work.equals(link) ? "作业列表" : "打开任务")));
                }
            } catch (InterruptedException cancelled) { throw cancelled; }
            catch (Exception error) { result.failures++; }
            report.send(i + 1, courses.length(), "已处理 " + (i + 1) + "/" + courses.length() + " 门课");
        }
        return result;
    }

    private static JSONArray rows(JSONObject response) {
        JSONObject data = response.optJSONObject("data");
        JSONArray list = data == null ? null : data.optJSONArray("list");
        return list == null ? new JSONArray() : list;
    }

    private static String category(int type) {
        switch (type) {
            case 3: return "互动答题";
            case 4: return "作业";
            case 5: return "话题";
            case 6: return "测试";
            case 26: return "问卷";
            default: return null;
        }
    }

    private static long remaining(String text) {
        Matcher time = REMAINING.matcher(text);
        if (!time.find()) return 0;
        return (number(time.group(1)) * 1440 + number(time.group(2)) * 60 + number(time.group(3))) * 60000;
    }
    private static long number(String input) { return input == null ? 0 : Long.parseLong(input); }
}
