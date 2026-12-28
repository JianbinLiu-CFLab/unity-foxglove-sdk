cmake_minimum_required(VERSION 3.8)
project(terun_interfaces_v1)

find_package(ament_cmake REQUIRED)
find_package(rosidl_default_generators REQUIRED)
find_package(builtin_interfaces REQUIRED)

rosidl_generate_interfaces(${PROJECT_NAME}
  "msg/SampleCustomStateE57FAE86F8FE.msg"
  "msg/SampleNestedState2D648BBA9F42.msg"
  "msg/SampleCustomStateE57FAE86F8FEEnvelope.msg"
  DEPENDENCIES builtin_interfaces
)

ament_export_dependencies(rosidl_default_runtime)
ament_package()
