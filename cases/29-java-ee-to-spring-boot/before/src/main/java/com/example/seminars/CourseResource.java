package com.example.seminars;

import java.util.ArrayList;
import java.util.List;

import javax.ejb.EJB;
import javax.ejb.Stateless;
import javax.ws.rs.GET;
import javax.ws.rs.POST;
import javax.ws.rs.Path;
import javax.ws.rs.PathParam;
import javax.ws.rs.Produces;
import javax.ws.rs.QueryParam;
import javax.ws.rs.core.MediaType;

@Stateless
@Path("/courses")
@Produces(MediaType.APPLICATION_JSON)
public class CourseResource {

    @EJB
    private CourseService courses;

    @GET
    public List<CourseView> list(@QueryParam("limit") int limit) {
        List<CourseView> views = new ArrayList<>();
        for (Course course : courses.list(limit)) {
            views.add(CourseView.of(course));
        }
        return views;
    }

    @GET
    @Path("/{code}")
    public CourseView get(@PathParam("code") String code) {
        return CourseView.of(courses.find(code));
    }

    @POST
    @Path("/{code}/cancel")
    public void cancel(@PathParam("code") String code) {
        courses.cancel(code);
    }
}
