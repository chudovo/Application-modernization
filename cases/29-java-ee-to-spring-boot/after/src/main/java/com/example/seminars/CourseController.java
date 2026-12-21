package com.example.seminars;

import java.util.ArrayList;
import java.util.List;

import org.springframework.beans.factory.annotation.Autowired;
import org.springframework.http.HttpStatus;
import org.springframework.web.bind.annotation.GetMapping;
import org.springframework.web.bind.annotation.PathVariable;
import org.springframework.web.bind.annotation.PostMapping;
import org.springframework.web.bind.annotation.RequestMapping;
import org.springframework.web.bind.annotation.RequestParam;
import org.springframework.web.bind.annotation.ResponseStatus;
import org.springframework.web.bind.annotation.RestController;

@RestController
@RequestMapping("/api/courses")
public class CourseController {

    @Autowired
    private CourseService courses;

    @GetMapping
    public List<CourseView> list(@RequestParam(name = "limit", defaultValue = "0") int limit) {
        List<CourseView> views = new ArrayList<>();
        for (Course course : courses.list(limit)) {
            views.add(CourseView.of(course));
        }
        return views;
    }

    @GetMapping("/{code}")
    public CourseView get(@PathVariable("code") String code) {
        return CourseView.of(courses.find(code));
    }

    @PostMapping("/{code}/cancel")
    @ResponseStatus(HttpStatus.NO_CONTENT)
    public void cancel(@PathVariable("code") String code) {
        courses.cancel(code);
    }
}
