/**************************************************************************/
/*  physics_direct_space_state_2d.h                                       */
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
#include "servers/physics_2d/physics_server_2d_types.h"
#include "servers/physics_2d/queries/physics_cast_motion_result_2d.h"
#include "servers/physics_2d/queries/physics_collide_shape_result_2d.h"
#include "servers/physics_2d/queries/physics_get_rest_info_result_2d.h"
#include "servers/physics_2d/queries/physics_intersect_point_result_2d.h"
#include "servers/physics_2d/queries/physics_intersect_ray_result_2d.h"
#include "servers/physics_2d/queries/physics_intersect_shape_result_2d.h"
#include "servers/physics_2d/queries/physics_point_query_parameters_2d.h"
#include "servers/physics_2d/queries/physics_ray_query_parameters_2d.h"
#include "servers/physics_2d/queries/physics_shape_query_parameters_2d.h"

class PhysicsRayQueryResult2D : public RefCounted {
	GDCLASS(PhysicsRayQueryResult2D, RefCounted);

protected:
	static void _bind_methods();

public:
	PS2DT::RayResult result;

	Vector2 get_position() const { return result.position; }
	Vector2 get_normal() const { return result.normal; }
	RID get_rid() const { return result.rid; }
	ObjectID get_collider_id() const { return result.collider_id; }
	Object *get_collider() const { return result.get_collider(); }
	int get_shape() const { return result.shape; }
};

class PhysicsShapeQueryResults2D : public RefCounted {
	GDCLASS(PhysicsShapeQueryResults2D, RefCounted);

protected:
	static void _bind_methods();

public:
	Vector<PS2DT::ShapeResult> results;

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

class PhysicsShapeRestInfo2D : public RefCounted {
	GDCLASS(PhysicsShapeRestInfo2D, RefCounted);

protected:
	static void _bind_methods();

public:
	PS2DT::ShapeRestInfo rest;

	Vector2 get_point() const { return rest.point; }
	Vector2 get_normal() const { return rest.normal; }
	RID get_rid() const { return rest.rid; }
	ObjectID get_collider_id() const { return rest.collider_id; }
	int get_shape() const { return rest.shape; }
	Vector2 get_linear_velocity() const { return rest.linear_velocity; }
};

class PhysicsShapeCastResult2D : public PhysicsShapeRestInfo2D {
	GDCLASS(PhysicsShapeCastResult2D, PhysicsShapeRestInfo2D);

protected:
	static void _bind_methods();

public:
	real_t closest_safe = 1.0;
	real_t closest_unsafe = 1.0;

	real_t get_closest_safe() const { return closest_safe; }
	real_t get_closest_unsafe() const { return closest_unsafe; }
};

class PhysicsDirectSpaceState2D : public Object {
	GDCLASS(PhysicsDirectSpaceState2D, Object);

	Ref<PhysicsRayQueryResult2D> _intersect_ray(RequiredParam<PhysicsRayQueryParameters2D> rp_ray_query);
	Ref<PhysicsShapeQueryResults2D> _intersect_point(RequiredParam<PhysicsPointQueryParameters2D> rp_point_query, int p_max_results = 32);
	Ref<PhysicsShapeQueryResults2D> _intersect_shape(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query, int p_max_results = 32);
	Ref<PhysicsShapeCastResult2D> _cast_motion(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query);
	TypedArray<Vector2> _collide_shape(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, int p_max_results = 32);
	Ref<PhysicsShapeRestInfo2D> _get_rest_info(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query);

	bool _intersect_ray_into(RequiredParam<PhysicsRayQueryParameters2D> p_ray_query, RequiredParam<PhysicsIntersectRayResult2D> p_result);
	bool _intersect_point_into(RequiredParam<PhysicsPointQueryParameters2D> p_point_query, RequiredParam<PhysicsIntersectPointResult2D> p_result);
	bool _intersect_shape_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsIntersectShapeResult2D> p_result);
	bool _cast_motion_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsCastMotionResult2D> p_result);
	bool _collide_shape_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsCollideShapeResult2D> p_result);
	bool _get_rest_info_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsGetRestInfoResult2D> p_result);

protected:
	static void _bind_methods();

public:
	struct QueryTransformDerivation {
		Transform2D parent_global;
		Transform2D parent_inverse;
		bool enabled = false;
		bool has_canvas_item = false;

		explicit QueryTransformDerivation(ObjectID p_canvas_item);
		Transform2D derive_transform(const Transform2D &p_transform) const {
			return enabled ? parent_global * (parent_inverse * p_transform) : p_transform;
		}
		Vector2 derive_position(const Vector2 &p_position) const {
			return enabled ? parent_global.xform(parent_inverse.xform(p_position)) : p_position;
		}
	};

	virtual bool intersect_ray(const PS2DT::RayParameters &p_parameters, PS2DT::RayResult &r_result) = 0;
	virtual int intersect_point(const PS2DT::PointParameters &p_parameters, PS2DT::ShapeResult *r_results, int p_result_max) = 0;
	virtual int intersect_shape(const PS2DT::ShapeParameters &p_parameters, PS2DT::ShapeResult *r_results, int p_result_max) = 0;
	virtual bool cast_motion(const PS2DT::ShapeParameters &p_parameters, real_t &p_closest_safe, real_t &p_closest_unsafe, PS2DT::ShapeRestInfo *r_info = nullptr) = 0;
	virtual bool collide_shape(const PS2DT::ShapeParameters &p_parameters, Vector2 *r_results, int p_result_max, int &r_result_count) = 0;
	virtual bool rest_info(const PS2DT::ShapeParameters &p_parameters, PS2DT::ShapeRestInfo *r_info) = 0;

	PhysicsDirectSpaceState2D();
};
