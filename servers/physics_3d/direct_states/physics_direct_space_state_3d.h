/**************************************************************************/
/*  physics_direct_space_state_3d.h                                       */
/**************************************************************************/
/*                         This file is part of:                          */
/*                             GODOT ENGINE                               */
/*                        https://godotengine.org                         */
/**************************************************************************/
/* Copyright (c) 2014-present Godot Engine contributors (see AUTHORS.md). */
/* Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.                  */
/*                                                                        */
/* Permission is hereby granted, free of charge, to any person obtaining  */
/* a copy of this software and associated documentation files (the        */
/* "Software"), to deal in the Software without restriction, including    */
/* without limitation the rights to use, copy, modify, merge, publish,    */
/* distribute, sublicense, and/or sell copies of the Software, and to     */
/* permit persons to whom the Software is furnished to do so, subject to  */
/* the following conditions:                                              */
/*                                                                        */
/* The above copyright notice and this permission notice shall be         */
/* included in all copies or substantial portions of the Software.        */
/*                                                                        */
/* THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,        */
/* EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF     */
/* MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. */
/* IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY   */
/* CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,   */
/* TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE      */
/* SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.                 */
/**************************************************************************/

#pragma once

#include "core/variant/type_info.h"
#include "servers/physics_3d/physics_server_3d_types.h"
#include "servers/physics_3d/queries/physics_cast_motion_result_3d.h"
#include "servers/physics_3d/queries/physics_collide_shape_result_3d.h"
#include "servers/physics_3d/queries/physics_get_rest_info_result_3d.h"
#include "servers/physics_3d/queries/physics_intersect_point_result_3d.h"
#include "servers/physics_3d/queries/physics_intersect_ray_result_3d.h"
#include "servers/physics_3d/queries/physics_intersect_shape_result_3d.h"
#include "servers/physics_3d/queries/physics_point_query_parameters_3d.h"
#include "servers/physics_3d/queries/physics_ray_query_parameters_3d.h"
#include "servers/physics_3d/queries/physics_shape_query_parameters_3d.h"

class PhysicsRayQueryResult3D : public RefCounted {
	GDCLASS(PhysicsRayQueryResult3D, RefCounted);

protected:
	static void _bind_methods();

public:
	PS3DT::RayResult result;

	Vector3 get_position() const { return result.position; }
	Vector3 get_normal() const { return result.normal; }
	RID get_rid() const { return result.rid; }
	ObjectID get_collider_id() const { return result.collider_id; }
	Object *get_collider() const { return result.get_collider(); }
	int get_shape() const { return result.shape; }
	int get_face_index() const { return result.face_index; }
};

class PhysicsShapeQueryResults3D : public RefCounted {
	GDCLASS(PhysicsShapeQueryResults3D, RefCounted);

protected:
	static void _bind_methods();

public:
	Vector<PS3DT::ShapeResult> results;

	int get_collision_count() const { return results.size(); }
	RID get_rid(int p_index) const {
		ERR_FAIL_INDEX_V(p_index, results.size(), RID());
		return results[p_index].rid;
	}
	ObjectID get_collider_id(int p_index) const {
		ERR_FAIL_INDEX_V(p_index, results.size(), ObjectID());
		return results[p_index].collider_id;
	}
	Object *get_collider(int p_index) const {
		ERR_FAIL_INDEX_V(p_index, results.size(), nullptr);
		return results[p_index].get_collider();
	}
	int get_shape(int p_index) const {
		ERR_FAIL_INDEX_V(p_index, results.size(), -1);
		return results[p_index].shape;
	}
};

class PhysicsShapeRestInfo3D : public RefCounted {
	GDCLASS(PhysicsShapeRestInfo3D, RefCounted);

protected:
	static void _bind_methods();

public:
	PS3DT::ShapeRestInfo rest;

	Vector3 get_point() const { return rest.point; }
	Vector3 get_normal() const { return rest.normal; }
	RID get_rid() const { return rest.rid; }
	ObjectID get_collider_id() const { return rest.collider_id; }
	int get_shape() const { return rest.shape; }
	Vector3 get_linear_velocity() const { return rest.linear_velocity; }
};

class PhysicsShapeCastResult3D : public PhysicsShapeRestInfo3D {
	GDCLASS(PhysicsShapeCastResult3D, PhysicsShapeRestInfo3D);

protected:
	static void _bind_methods();

public:
	real_t closest_safe = 1.0;
	real_t closest_unsafe = 1.0;

	real_t get_closest_safe() const { return closest_safe; }
	real_t get_closest_unsafe() const { return closest_unsafe; }
};

class PhysicsDirectSpaceState3D : public Object {
	GDCLASS(PhysicsDirectSpaceState3D, Object);

private:
	Ref<PhysicsRayQueryResult3D> _intersect_ray(RequiredParam<PhysicsRayQueryParameters3D> rp_ray_query);
	Ref<PhysicsShapeQueryResults3D> _intersect_point(RequiredParam<PhysicsPointQueryParameters3D> rp_point_query, int p_max_results = 32);
	Ref<PhysicsShapeQueryResults3D> _intersect_shape(RequiredParam<PhysicsShapeQueryParameters3D> rp_shape_query, int p_max_results = 32);
	Ref<PhysicsShapeCastResult3D> _cast_motion(RequiredParam<PhysicsShapeQueryParameters3D> rp_shape_query);
	TypedArray<Vector3> _collide_shape(RequiredParam<PhysicsShapeQueryParameters3D> p_shape_query, int p_max_results = 32);
	Ref<PhysicsShapeRestInfo3D> _get_rest_info(RequiredParam<PhysicsShapeQueryParameters3D> rp_shape_query);

	bool _intersect_ray_into(RequiredParam<PhysicsRayQueryParameters3D> p_ray_query, RequiredParam<PhysicsIntersectRayResult3D> p_result);
	bool _intersect_point_into(RequiredParam<PhysicsPointQueryParameters3D> p_point_query, RequiredParam<PhysicsIntersectPointResult3D> p_result);
	bool _intersect_shape_into(RequiredParam<PhysicsShapeQueryParameters3D> p_shape_query, RequiredParam<PhysicsIntersectShapeResult3D> p_result);
	bool _cast_motion_into(RequiredParam<PhysicsShapeQueryParameters3D> p_shape_query, RequiredParam<PhysicsCastMotionResult3D> p_result);
	bool _collide_shape_into(RequiredParam<PhysicsShapeQueryParameters3D> p_shape_query, RequiredParam<PhysicsCollideShapeResult3D> p_result);
	bool _get_rest_info_into(RequiredParam<PhysicsShapeQueryParameters3D> p_shape_query, RequiredParam<PhysicsGetRestInfoResult3D> p_result);

protected:
	static void _bind_methods();

public:
	static GlobalTransformDerivation3D get_query_transform_derivation(ObjectID p_node_3d);

	virtual bool intersect_ray(const PS3DT::RayParameters &p_parameters, PS3DT::RayResult &r_result) = 0;
	virtual int intersect_point(const PS3DT::PointParameters &p_parameters, PS3DT::ShapeResult *r_results, int p_result_max) = 0;
	virtual int intersect_shape(const PS3DT::ShapeParameters &p_parameters, PS3DT::ShapeResult *r_results, int p_result_max) = 0;
	virtual bool cast_motion(const PS3DT::ShapeParameters &p_parameters, real_t &p_closest_safe, real_t &p_closest_unsafe, PS3DT::ShapeRestInfo *r_info = nullptr) = 0;
	virtual bool collide_shape(const PS3DT::ShapeParameters &p_parameters, Vector3 *r_results, int p_result_max, int &r_result_count) = 0;
	virtual bool rest_info(const PS3DT::ShapeParameters &p_parameters, PS3DT::ShapeRestInfo *r_info) = 0;

	virtual Vector3 get_closest_point_to_object_volume(RID p_object, const Vector3 p_point) const = 0;

	PhysicsDirectSpaceState3D();
};
