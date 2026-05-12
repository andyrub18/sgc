# Architecture

The SGC project archtecture is as follow from the src root folder:

- we have the db folder that contains the database configurations
- we have the integration folder that contains the third party libraries configurations
- We have the lib folder that will have our slices (a slice is cohesive set of files that describe the business logic of a feature. It has model, data layer, services, functions necessary to set out a feature)
- And last but not least, we have the routes that is what the user see and how it navigates through the application

## Dependency flows

The dependency flow is as follow to reduce coupling:

- The routes folder is dependent of the lib folder
- The lib folder depends of the the integration folder and the db folder

## The lib folder

It's probably the most important folder of our application. It contains the business logic of the application so it must follow the rules and must not violate them unless it's marked as an absolute necessity:

- The slices does not explicitely communicates unless a slice expose a public api for other slices
- The slices are internaly cohesive but not coupled to other slice unless it's explicitely mentionned
- Each slice can evolve on it's own without affecting other slice
- We have the shared folder that contains utility, types, functions etc... that can be used in all the slices
