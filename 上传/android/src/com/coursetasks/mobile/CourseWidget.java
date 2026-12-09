package com.coursetasks.mobile;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.res.Configuration;
import android.os.Build;
import android.os.Bundle;
import android.util.SizeF;
import android.view.View;
import android.widget.RemoteViews;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

public final class CourseWidget extends AppWidgetProvider {
    private static final int[] HEIGHTS = { 130, 168, 210, 252, 294, 336 };

    static void refresh(Context context) {
        AppWidgetManager manager = AppWidgetManager.getInstance(context);
        int[] widgets = manager.getAppWidgetIds(new ComponentName(context, CourseWidget.class));
        if (widgets.length == 0) return;
        TaskStore data = TaskStore.read(context);
        for (int id : widgets) draw(context, manager, id, data);
    }

    @Override public void onUpdate(Context context, AppWidgetManager manager, int[] ids) {
        TaskStore data = TaskStore.read(context);
        for (int id : ids) draw(context, manager, id, data);
    }

    @Override public void onAppWidgetOptionsChanged(Context context, AppWidgetManager manager, int id, Bundle options) {
        super.onAppWidgetOptionsChanged(context, manager, id, options);
        draw(context, manager, id, TaskStore.read(context));
    }

    private static void draw(Context context, AppWidgetManager manager, int id, TaskStore data) {
        TaskStore.Day day = new TaskStore.Day();
        List<TaskStore.Item> active = data.sorted(false, day);
        int overdue = 0, today = 0;
        for (TaskStore.Item item : active) {
            int group = day.group(item);
            if (group == 0) overdue++;
            if (group == 1) today++;
        }
        String counts = "待办 " + active.size() + "   逾期 " + overdue + "   今日 " + today;
        RemoteViews views;
        if (Build.VERSION.SDK_INT >= 31) {
            Map<SizeF, RemoteViews> layouts = new LinkedHashMap<>();
            layouts.put(new SizeF(104, 105), compact(context, id, data, day, active, overdue, today));
            for (int i = 0; i < HEIGHTS.length; i++) layouts.put(new SizeF(190, HEIGHTS[i]),
                layout(context, id, data, day, active, counts, i + 1));
            views = new RemoteViews(layouts);
        } else {
            int height = manager.getAppWidgetOptions(id).getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT, 175);
            int shown = 1;
            for (int i = 1; i < HEIGHTS.length; i++) if (height >= HEIGHTS[i]) shown = i + 1;
            int width = manager.getAppWidgetOptions(id).getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_WIDTH, 104);
            views = width < 190 || height < 130 ? compact(context, id, data, day, active, overdue, today)
                : layout(context, id, data, day, active, counts, shown);
        }
        manager.updateAppWidget(id, views);
    }

    private static RemoteViews compact(Context context, int id, TaskStore data, TaskStore.Day day,
                                       List<TaskStore.Item> items, int overdue, int today) {
        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.course_widget_compact);
        views.setOnClickPendingIntent(R.id.widget_root, open(context, id, "", ""));
        views.setOnClickPendingIntent(R.id.widget_refresh, open(context, id, "refresh", ""));
        views.setTextViewText(R.id.widget_summary, "逾期 " + overdue + " · 今日 " + today);
        if (items.isEmpty()) {
            views.setTextViewText(R.id.widget_task_title, data.refreshedAt > 0 ? "暂无待办" : "连接课程平台");
            views.setOnClickPendingIntent(R.id.widget_task, open(context, id, "", ""));
        } else {
            TaskStore.Item first = items.get(0);
            views.setTextViewText(R.id.widget_task_title, first.title);
            views.setTextViewText(R.id.widget_task_due, day.due(first));
            views.setOnClickPendingIntent(R.id.widget_task, open(context, id, "task", first.id));
        }
        views.setTextViewText(R.id.widget_status, !data.warnings.isEmpty() ? "同步有部分错误" :
            data.refreshedAt == 0 ? "尚未同步" : items.size() + " 项 · " + TaskStore.stamp(data.refreshedAt, "HH:mm"));
        return views;
    }

    private static RemoteViews layout(Context context, int id, TaskStore data, TaskStore.Day day,
                                      List<TaskStore.Item> items, String counts, int slots) {
        RemoteViews views = new RemoteViews(context.getPackageName(), R.layout.course_widget);
        views.setOnClickPendingIntent(R.id.widget_root, open(context, id, "", ""));
        views.setOnClickPendingIntent(R.id.widget_refresh, open(context, id, "refresh", ""));
        views.setTextViewText(R.id.widget_summary, counts);
        views.setViewVisibility(R.id.widget_rows, items.isEmpty() ? View.GONE : View.VISIBLE);
        views.setViewVisibility(R.id.widget_empty, items.isEmpty() ? View.VISIBLE : View.GONE);
        views.setTextViewText(R.id.widget_empty, data.refreshedAt > 0 ? "暂无待办" : "打开 App 连接课程平台");
        views.removeAllViews(R.id.widget_rows);
        int shown = Math.min(slots, items.size());
        boolean dark = (context.getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
            == Configuration.UI_MODE_NIGHT_YES;
        for (int i = 0; i < shown; i++) {
            TaskStore.Item task = items.get(i);
            RemoteViews row = new RemoteViews(context.getPackageName(), R.layout.course_widget_row);
            row.setTextViewText(R.id.widget_task_title, task.title);
            row.setTextViewText(R.id.widget_task_due, day.due(task));
            if (day.group(task) == 0) row.setTextColor(R.id.widget_task_due, dark ? 0xffffaaa3 : 0xffa43832);
            row.setTextViewText(R.id.widget_task_details, TaskStore.label(task.platform)
                + (task.course.isEmpty() ? "" : " · " + task.course)
                + (task.category.isEmpty() ? "" : " · " + task.category));
            row.setOnClickPendingIntent(R.id.widget_task, open(context, id, "task", task.id));
            views.addView(R.id.widget_rows, row);
        }
        String footer = data.refreshedAt > 0 ? "最近同步 " + TaskStore.stamp(data.refreshedAt, "M/d HH:mm") : "尚未同步";
        if (!data.warnings.isEmpty()) footer += " · 有读取失败";
        else if (items.size() > shown) footer += " · 另有 " + (items.size() - shown) + " 项";
        views.setTextViewText(R.id.widget_status, footer);
        return views;
    }

    private static PendingIntent open(Context context, int id, String action, String task) {
        Intent intent = new Intent(context, MainActivity.class)
            .setAction("com.coursetasks.mobile.WIDGET." + id + "." + action + "." + task)
            .putExtra("courseAction", action).putExtra("courseTask", task);
        return PendingIntent.getActivity(context, id, intent, PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
    }
}
