cmake_minimum_required(VERSION 3.8)
project(terun_interfaces_v1)

find_package(ament_cmake REQUIRED)
find_package(rosidl_default_generators REQUIRED)
find_package(builtin_interfaces REQUIRED)

rosidl_generate_interfaces(${PROJECT_NAME}
  "msg/Phase181NestedState52A71D0FF7A2.msg"
  "msg/Phase181State295C529AC988.msg"
  "msg/Phase181State295C529AC988Envelope.msg"
  DEPENDENCIES builtin_interfaces
)

ament_export_dependencies(rosidl_default_runtime)
ament_package()
