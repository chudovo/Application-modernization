package com.example.seminars;

import java.math.BigDecimal;

public class CourseView {

    public String code;
    public String title;
    public int capacity;
    public int seatsFree;
    public BigDecimal price;
    public boolean cancelled;

    public static CourseView of(Course course) {
        CourseView view = new CourseView();
        view.code = course.getCode();
        view.title = course.getTitle();
        view.capacity = course.getCapacity();
        view.seatsFree = course.getCapacity() - course.getSeatsTaken();
        view.price = course.getPrice();
        view.cancelled = course.isCancelled();
        return view;
    }
}
