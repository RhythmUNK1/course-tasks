package com.coursetasks.mobile;

import android.content.Context;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Calendar;
import java.util.Comparator;
import java.util.Date;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Set;

final class TaskStore {
    static final String CLASSROOM = "ketangpai";
    static final String CHAOXING = "chaoxing";
    static final String[] PLATFORMS = { CLASSROOM, CHAOXING };
    static final String[] GROUPS = { "已逾期", "今天", "明天", "之后", "无截止时间" };
    final ArrayList<Item> tasks = new ArrayList<>();
    final Set<String> done = new HashSet<>();
    final JSONObject enabled;
    final ArrayList<String> warnings = new ArrayList<>();
    long refreshedAt;

    private TaskStore(JSONObject json) {
        enabled = json.optJSONObject("enabled") == null ? new JSONObject() : json.optJSONObject("enabled");
        JSONArray rows = json.optJSONArray("tasks");
        if (rows != null) for (int i = 0; i < rows.length(); i++) {
            JSONObject row = rows.optJSONObject(i);
            if (row != null && !row.optString("id").isEmpty() && !row.optString("title").isEmpty()) tasks.add(new Item(row));
        }
        JSONArray completed = json.optJSONArray("done");
        if (completed != null) for (int i = 0; i < completed.length(); i++) done.add(completed.optString(i));
        JSONArray issues = json.optJSONArray("warnings");
        if (issues != null) for (int i = 0; i < issues.length(); i++) warnings.add(issues.optString(i));
        refreshedAt = json.optLong("refreshedAt");
    }

    static TaskStore read(Context context) {
        String raw = context.getSharedPreferences("course_tasks", Context.MODE_PRIVATE).getString("state", "{}");
        try { return new TaskStore(new JSONObject(raw)); }
        catch (JSONException ignored) { return new TaskStore(new JSONObject()); }
    }

    void save(Context context) {
        JSONArray rows = new JSONArray();
        for (Item item : tasks) rows.put(item.json);
        JSONObject json = object("tasks", rows, "done", new JSONArray(done), "enabled", enabled,
            "refreshedAt", refreshedAt, "warnings", new JSONArray(warnings));
        context.getSharedPreferences("course_tasks", Context.MODE_PRIVATE).edit()
            .putString("state", json.toString()).apply();
    }

    void connect(String key) { put(enabled, key, true); }

    boolean connected(String key) { return enabled.optBoolean(key); }

    void replacePlatform(String key, PortalReader.Result data) {
        LinkedHashMap<String, Item> unique = new LinkedHashMap<>();
        for (Item item : data.tasks) unique.put(item.id, item);
        if (data.failures > 0) for (Item item : tasks) {
            if (key.equals(item.platform) && !unique.containsKey(item.id)) unique.put(item.id, item);
        }
        tasks.removeIf(item -> key.equals(item.platform));
        tasks.addAll(unique.values());
    }

    List<Item> sorted(boolean completed, Day day) {
        List<Item> result = new ArrayList<>();
        for (Item item : tasks) if (done.contains(item.id) == completed) result.add(item);
        result.sort(Comparator.comparingInt(day::group)
            .thenComparingLong(item -> item.deadline > 0 ? item.deadline : Long.MAX_VALUE)
            .thenComparing(item -> item.title));
        return result;
    }

    Item find(String id) {
        for (Item item : tasks) if (item.id.equals(id)) return item;
        return null;
    }

    static String label(String key) { return CLASSROOM.equals(key) ? "课堂派" : "学习通"; }

    static String stamp(long instant, String pattern) {
        return new SimpleDateFormat(pattern, Locale.CHINA).format(new Date(instant));
    }

    static class Day {
        final long now = System.currentTimeMillis();
        final long tomorrow;
        final long afterTomorrow;

        Day() {
            Calendar clock = Calendar.getInstance();
            clock.setTimeInMillis(now);
            clock.set(Calendar.HOUR_OF_DAY, 0);
            clock.set(Calendar.MINUTE, 0);
            clock.set(Calendar.SECOND, 0);
            clock.set(Calendar.MILLISECOND, 0);
            clock.add(Calendar.DAY_OF_MONTH, 1);
            tomorrow = clock.getTimeInMillis();
            clock.add(Calendar.DAY_OF_MONTH, 1);
            afterTomorrow = clock.getTimeInMillis();
        }

        int group(Item item) {
            if (item.overdue || (item.deadline > 0 && item.deadline < now)) return 0;
            if (item.deadline <= 0) return 4;
            if (item.deadline < tomorrow) return 1;
            if (item.deadline < afterTomorrow) return 2;
            return 3;
        }

        String due(Item item) {
            if (item.deadline <= 0) return item.overdue ? "已逾期" : "无截止";
            if (group(item) == 0) return "逾期 " + stamp(item.deadline, "M/d HH:mm");
            if (group(item) == 1) return "今天 " + stamp(item.deadline, "HH:mm");
            if (group(item) == 2) return "明天 " + stamp(item.deadline, "HH:mm");
            return stamp(item.deadline, "M/d HH:mm");
        }
    }

    static final class Item {
        final JSONObject json;
        final String id, platform, course, title, category, url, destination;
        final long deadline;
        final boolean overdue;

        Item(JSONObject json) {
            this.json = json;
            id = json.optString("id");
            platform = json.optString("platform");
            course = json.optString("course");
            title = json.optString("title");
            category = json.optString("category");
            url = json.optString("url");
            destination = json.optString("destination", "打开任务");
            deadline = json.optLong("deadline");
            overdue = json.optBoolean("overdueFlag");
        }
    }

    static JSONObject object(Object... pairs) {
        JSONObject result = new JSONObject();
        for (int i = 0; i < pairs.length; i += 2) put(result, (String)pairs[i], pairs[i + 1]);
        return result;
    }

    private static void put(JSONObject target, String key, Object value) {
        try { target.put(key, value); }
        catch (JSONException error) { throw new IllegalArgumentException(error); }
    }
}
