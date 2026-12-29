"""Asks the DAGs of a folder when they would start on the given nights: fire_times.py DAGS_FOLDER DATE...
Run with the Python that has Airflow. The answer comes from the timetable of each DAG, not from this file:
a night is the time from midnight to noon in Germany, and the output is JSON, {date: {dag_id: [moments in UTC]}}."""
import json
import sys

import pendulum
from airflow.dag_processing.dagbag import DagBag
from airflow.serialization.serialized_objects import DagSerialization
from airflow.timetables.base import TimeRestriction

folder, dates = sys.argv[1], sys.argv[2:]
bag = DagBag(folder)
if bag.import_errors:
    sys.exit(str(bag.import_errors))

answer = {}
for date in dates:
    midnight = pendulum.parse(date + "T00:00:00", tz="Europe/Berlin")
    noon = midnight.add(hours=12)
    answer[date] = {}
    for dag_id, dag in sorted(bag.dags.items()):
        # the timetable as the scheduler has it: the DAG goes through the same serialization as on its way there
        timetable = DagSerialization.deserialize_dag(DagSerialization.serialize_dag(dag)).timetable
        moments, earliest = [], midnight.in_timezone("UTC")
        while True:
            info = timetable.next_dagrun_info(
                last_automated_data_interval=None,
                restriction=TimeRestriction(earliest=earliest, latest=None, catchup=True))
            if info is None or info.run_after >= noon:
                break
            moments.append(info.run_after.strftime("%Y-%m-%dT%H:%M:%SZ"))
            earliest = info.run_after.add(seconds=1)
        answer[date][dag_id] = moments
print("FIRE " + json.dumps(answer))
